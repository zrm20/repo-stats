import { randomUUID } from 'node:crypto';
import { existsSync, readFileSync } from 'node:fs';
import { join } from 'node:path';
import { backup, DatabaseSync } from 'node:sqlite';

const usage = 'Usage: node mods/source/RepoStats.Tracer/backfill-round.mjs <tracer-log> <session> <LevelGenerator.Start sequence> [--db <stats.db>] [--apply]';

function readRound(log, session, startSequence) {
  const rows = [];
  for (const line of readFileSync(log, 'utf8').split(/\r?\n/)) {
    const match = /^\S+ session=(\S+) seq=(\d+) hook=(\S+) started=(\S+)(.*)$/.exec(line);
    if (match?.[1] !== session) continue;
    const [, , sequence, hook, time, details] = match;
    const fields = new Map(Array.from(
      details.matchAll(/(?:^| )([\w.]+)=("(?:[^"\\]|\\.)*"|[^ ]+)/g),
      ([, key, value]) => [key, value.startsWith('"') ? JSON.parse(value) : value],
    ));
    rows.push({ sequence: Number(sequence), hook, time, fields });
  }
  const startIndex = rows.findIndex(row => row.sequence === startSequence && row.hook === 'LevelGenerator.Start');
  if (startIndex < 0) throw new Error('The selected LevelGenerator.Start entry was not found.');
  const isTransition = row => row.hook === 'RunManager.ChangeLevel' && row.fields.get('after.restarting') === 'true';
  const entry = rows.slice(0, startIndex).findLast(isTransition);
  const levelObject = entry?.fields.get('after.levelCurrent');
  const level = levelObject?.replace(/#-?\d+$/, '');
  if (!level?.startsWith('Level - ') || /^Level - (?:Main Menu|Lobby|Shop|Arena|Tutorial)\b/.test(level)) {
    throw new Error('The selected start has no supported playable level transition.');
  }
  const endIndex = rows.findIndex((row, index) => index > startIndex &&
    (isTransition(row) || row.hook === 'LevelGenerator.Start' || row.hook === 'RunManager.ResetProgress'));
  const end = rows[endIndex];
  if (!end || !isTransition(end) || end.fields.get('before.levelCurrent') !== levelObject) {
    throw new Error('The selected round has no confirmed ending transition.');
  }
  const failed = end.fields.get('arg._levelFailed') === 'true';
  const outcome = failed ? 'failed' : end.fields.get('arg._completedLevel') === 'true' ? 'completed' : 'interrupted';
  const players = new Map();
  const participants = new Set();
  const lastEnemyHits = new Map();
  const combat = [];
  const losses = [];
  for (const { hook, time, fields } of rows.slice(startIndex + 1, endIndex)) {
    if (hook === 'PlayerAvatar.AddToStatsManagerForced') {
      const id = fields.get('arg._steamID');
      if (isSteamId(id)) {
        participants.add(id);
        players.set(id, fields.get('arg._playerName') ?? null);
      }
    }
    if (hook === 'PlayerHealth.Hurt') {
      const avatar = fields.get('before.player.object');
      const enemy = fields.get('arg.enemyIndex.enemyName');
      const healthAfter = Number(fields.get('after.health'));
      const hitTime = Date.parse(time);
      const previousHit = lastEnemyHits.get(avatar);
      if (avatar && enemy?.trim() && healthAfter > 0 && healthAfter < Number(fields.get('before.health')) &&
          (!previousHit || hitTime >= previousHit.time)) {
        lastEnemyHits.set(avatar, { time: hitTime, enemy });
      }
    }
    if (hook === 'PlayerAvatar.PlayerDeathRPC' &&
        fields.get('before.player.deadSet') === 'false' && fields.get('after.player.deadSet') === 'true') {
      const id = fields.get('after.player.steamID');
      const victim = isSteamId(id) ? id : null;
      if (victim && !players.has(victim)) players.set(victim, fields.get('after.player.playerName') ?? null);
      const avatar = fields.get('before.player.object');
      const hit = lastEnemyHits.get(avatar);
      lastEnemyHits.delete(avatar);
      const elapsed = hit ? Date.parse(time) - hit.time : Infinity;
      const enemy = fields.get('arg.enemyIndex.enemyName');
      combat.push([time, 'player_death', enemy?.trim() ? enemy :
        elapsed >= 0 && elapsed <= 5000 ? hit.enemy : null, victim]);
    }
    if (hook === 'EnemyHealth.DeathImpulseRPC' &&
        fields.get('before.dead') === 'false' && fields.get('after.dead') === 'true') {
      combat.push([time, 'enemy_death', fields.get('after.enemy.enemyName') ?? null, null]);
    }
    if (hook === 'PhysGrabObjectImpactDetector.BreakRPC' && fields.get('arg._loseValue') === 'true') {
      const amount = Number(fields.get('arg.valueLost'));
      if (!Number.isFinite(amount) || amount <= 0) continue;
      const grabber = fields.get('after.lastGrabber.steamID');
      const id = isSteamId(grabber) ? grabber : null;
      if (id && !players.has(id)) players.set(id, fields.get('after.lastGrabber.playerName') ?? null);
      losses.push([time, amount, id]);
    }
  }
  if (!participants.size) throw new Error('No registered players were found in the selected round.');
  return { level, start: rows[startIndex].time, end: end.time, outcome, players, participants, combat, losses };
}

function isSteamId(id) {
  return /^\d{1,20}$/.test(id ?? '') && BigInt(id) > 0n && BigInt(id) <= 18446744073709551615n;
}

async function importRound(dbPath, round) {
  if (!existsSync(dbPath)) throw new Error('Stats database not found. Supply its path with --db.');
  const db = new DatabaseSync(dbPath);
  try {
    db.exec('PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000;');
    const existing = db.prepare('SELECT 1 FROM rounds WHERE level = ? AND started_at = ?');
    if (existing.get(round.level, round.start)) {
      console.log('This round is already in the database.');
      return;
    }
    const backupPath = dbPath + '.before-backfill-' + randomUUID() + '.bak';
    await backup(db, backupPath);
    console.log('Backup saved to ' + backupPath);
    db.exec('BEGIN IMMEDIATE');
    try {
      if (existing.get(round.level, round.start)) throw new Error('The round was added during backup.');
      db.exec(readFileSync(new URL('../../../stats/database/schema.sql', import.meta.url), 'utf8'));
      if (db.prepare('PRAGMA user_version').get().user_version === 0) {
        db.exec(readFileSync(new URL('../../../stats/database/migration-001.sql', import.meta.url), 'utf8'));
      }
      if (db.prepare('PRAGMA user_version').get().user_version === 1) {
        db.exec(readFileSync(new URL('../../../stats/database/migration-002.sql', import.meta.url), 'utf8'));
      }
      const runId = randomUUID().replaceAll('-', '');
      const roundId = randomUUID().replaceAll('-', '');
      db.prepare('INSERT INTO runs (id, started_at, ended_at, outcome) VALUES (?, ?, ?, ?)')
        .run(runId, round.start, round.end, round.outcome === 'failed' ? 'failed' : 'left_playable_levels');
      db.prepare('INSERT INTO rounds (id, run_id, round_number, level, started_at, ended_at, outcome) VALUES (?, ?, 1, ?, ?, ?, ?)')
        .run(roundId, runId, round.level, round.start, round.end, round.outcome);
      const addPlayer = db.prepare('INSERT OR IGNORE INTO players (steam_id, display_name) VALUES (?, ?)');
      for (const [id, name] of round.players) addPlayer.run(id, name);
      const addParticipant = db.prepare('INSERT INTO round_players (round_id, steam_id) VALUES (?, ?)');
      for (const id of round.participants) addParticipant.run(roundId, id);
      const addCombat = db.prepare('INSERT INTO enemy_events (round_id, occurred_at, kind, enemy_name, victim_steam_id) VALUES (?, ?, ?, ?, ?)');
      for (const event of round.combat) addCombat.run(roundId, ...event);
      const addLoss = db.prepare("INSERT INTO events (round_id, occurred_at, kind, amount, last_grabber_id) VALUES (?, ?, 'valuable_loss', ?, ?)");
      for (const event of round.losses) addLoss.run(roundId, ...event);
      db.exec('COMMIT');
    } catch (error) {
      db.exec('ROLLBACK');
      throw error;
    }
  } finally {
    db.close();
  }
  console.log('Round imported.');
}

try {
  const [log, session, sequence, ...options] = process.argv.slice(2);
  if (!log || !session || !/^\d+$/.test(sequence ?? '')) throw new Error(usage);
  let dbPath = process.env.LOCALAPPDATA && join(process.env.LOCALAPPDATA, 'RepoStats', 'stats.db');
  let apply = false;
  while (options.length) {
    const option = options.shift();
    if (option === '--apply') apply = true;
    else if (option === '--db' && options[0] && !options[0].startsWith('--')) dbPath = options.shift();
    else throw new Error(usage);
  }
  const round = readRound(log, session, Number(sequence));
  console.log(JSON.stringify({
    level: round.level, startedAt: round.start, endedAt: round.end, outcome: round.outcome,
    players: round.participants.size,
    playerDeaths: round.combat.filter(([, kind]) => kind === 'player_death').length,
    enemyDeaths: round.combat.filter(([, kind]) => kind === 'enemy_death').length,
    valueLossEvents: round.losses.length,
    observedValueLoss: round.losses.reduce((sum, [, amount]) => sum + amount, 0),
  }, null, 2));
  if (apply) {
    if (!dbPath) throw new Error('Supply the database path with --db.');
    await importRound(dbPath, round);
  }
} catch (error) {
  console.error(error.message);
  process.exitCode = 1;
}
