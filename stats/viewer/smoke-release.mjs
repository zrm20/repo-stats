import assert from 'node:assert/strict';
import { spawn, spawnSync } from 'node:child_process';
import { once } from 'node:events';
import { mkdirSync, mkdtempSync, readFileSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { createInterface } from 'node:readline';
import { DatabaseSync } from 'node:sqlite';

const launcher = resolve(process.argv[2]);
const windows = process.platform === 'win32';
const temp = mkdtempSync(join(tmpdir(), 'repo-stats viewer-'));
const dbDirectory = join(temp, 'RepoStats');
const dbPath = join(dbDirectory, 'stats.db');
const command = windows ? process.env.ComSpec : launcher;
const options = {
  cwd: temp,
  env: { ...process.env, LOCALAPPDATA: temp, PATH: '' },
  windowsVerbatimArguments: windows
};

function commandArgs(args) {
  return windows ? ['/d', '/s', '/c', '""' + launcher + '" ' + args.map(arg => '"' + arg + '"').join(' ') + '"'] : args;
}

function run(args, status = 0) {
  const result = spawnSync(command, commandArgs(args), { ...options, encoding: 'utf8', timeout: 15000 });
  if (result.error) throw result.error;
  assert.equal(result.status, status, result.stdout + result.stderr);
  return result.stdout + result.stderr;
}

async function checkViewer(args, color, combat = { kills: [], weapons: [] }) {
  const child = spawn(command, commandArgs([...args, '--no-open']), options);
  const closed = once(child, 'close');
  const lines = createInterface({ input: child.stdout });
  let stderr = '';
  child.stderr.setEncoding('utf8').on('data', chunk => { stderr += chunk; });
  const signal = AbortSignal.timeout(15000);
  try {
    const [line] = await Promise.race([
      once(lines, 'line', { signal }),
      closed.then(() => { throw new Error(stderr); })
    ]);
    const url = line.match(/http:\/\/127\.0\.0\.1:\d+\//)?.[0];
    assert.ok(url, line);
    const html = await fetch(url, { signal });
    assert.equal(html.status, 200);
    assert.match(await html.text(), /<title>R\.E\.P\.O\. Stats<\/title>/);
    for (const asset of ['app.js', 'app.css']) {
      const response = await fetch(url + asset, { signal });
      assert.equal(response.status, 200);
      assert.ok((await response.text()).length > 0);
    }
    const response = await fetch(url + 'api/profiles', { signal });
    assert.equal(response.status, 200);
    const { players, crews, runs } = await response.json();
    assert.deepEqual(players.find(player => player.id === '123'), {
      id: '123', name: 'Test Player', color, rounds: 3, runs: 2,
      loss: { events: 2, value: 1734 },
      ...combat,
      deaths: color ? [['Test Enemy', 1]] : []
    });
    assert.deepEqual(players.find(player => player.id === '456').loss, { events: 0, value: 0 });
    const multiplayer = runs.find(run => run.id === 'run-2');
    assert.deepEqual(multiplayer.stats.players['123'].deaths,
      color ? [['Test Enemy', 1]] : []);
    const solo = crews.find(crew => crew.members.length === 1);
    assert.equal(solo.value, 1234);
    assert.deepEqual(solo.kills, [['Test Enemy', 1]]);
    assert.deepEqual(solo.deaths, [['Unknown', 1]]);
    assert.deepEqual(solo.participation, { 123: 1 });
    const crew = crews.find(crew => crew.members.length === 2);
    assert.equal(crew.value, 500);
    assert.deepEqual(crew.weapons, combat.weapons);
    assert.deepEqual(crew.playerKills, combat.kills.length ? { 123: 1 } : {});
    assert.deepEqual(multiplayer.stats.weapons, combat.weapons);
    const round = multiplayer.rounds.find(round => round.id === 'round-3');
    assert.deepEqual(round.stats.players['123'].kills, combat.kills);
    assert.deepEqual(round.stats.players['123'].weapons, combat.weapons);
  } finally {
    lines.close();
    if (windows && child.exitCode === null && child.pid) {
      const taskkill = join(process.env.SystemRoot, 'System32', 'taskkill.exe');
      spawnSync(taskkill, ['/pid', String(child.pid), '/t', '/f'], { timeout: 5000 });
    }
    child.kill();
    await closed;
  }
}

function writeDatabase(update) {
  const db = new DatabaseSync(dbPath);
  try {
    update(db);
  } finally {
    db.close();
  }
}

try {
  mkdirSync(dbDirectory);
  writeDatabase(db => {
    db.exec(readFileSync(new URL('../database/schema.sql', import.meta.url), 'utf8'));
    db.exec(
      "INSERT INTO players VALUES ('123', 'Test Player');" +
      "INSERT INTO runs (id, started_at) VALUES ('run-1', '2025-01-01');" +
      "INSERT INTO rounds VALUES ('round-1', 'run-1', 1, 'Test Map', '2025-01-01', '2025-01-01', 'completed');" +
      "INSERT INTO round_players VALUES ('round-1', '123');" +
      "INSERT INTO events (round_id, occurred_at, kind, amount, last_grabber_id) VALUES " +
        "('round-1', '2025-01-01', 'valuable_loss', 1234, '123');" +
      "INSERT INTO enemy_events (round_id, occurred_at, kind, enemy_name) VALUES " +
          "('round-1', '2025-01-01', 'enemy_death', 'Test Enemy'), ('round-1', '2025-01-01', 'player_death', NULL);" +
      "INSERT INTO players VALUES ('456', 'Second Player');" +
      "INSERT INTO runs (id, started_at) VALUES ('run-2', '2025-01-02');" +
      "INSERT INTO rounds VALUES ('round-2', 'run-2', 1, 'Test Map', '2025-01-02', '2025-01-02', 'completed'), " +
          "('round-3', 'run-2', 2, 'Test Map', '2025-01-02', '2025-01-02', 'completed');" +
      "INSERT INTO round_players VALUES ('round-2', '123'), ('round-3', '123'), ('round-3', '456');" +
      "INSERT INTO events (round_id, occurred_at, kind, amount, last_grabber_id) VALUES " +
        "('round-3', '2025-01-02', 'valuable_loss', 500, '123');"
    );
  });

  const before = readFileSync(dbPath);
  assert.match(run(['--help']), /Usage:/);
  await checkViewer(['--db', dbPath], null);
  assert.match(run(['--db', join(temp, 'missing.db')], 1), /No tracer database/);
  if (windows) await checkViewer([], null);
  else assert.match(run([], 1), /Provide a tracer database/);
  assert.deepEqual(readFileSync(dbPath), before);

  writeDatabase(db => {
    db.exec(readFileSync(new URL('../database/migration-001.sql', import.meta.url), 'utf8'));
    db.exec(readFileSync(new URL('../database/migration-002.sql', import.meta.url), 'utf8'));
    db.exec("UPDATE players SET last_color = '#aabbcc' WHERE steam_id = '123'");
    db.exec("INSERT INTO enemy_events (round_id, occurred_at, kind, enemy_name, victim_steam_id) VALUES " +
      "('round-3', '2025-01-02', 'player_death', 'Test Enemy', '123')");
  });
  const migrated = readFileSync(dbPath);
  await checkViewer(['--db', dbPath], '#aabbcc');
  assert.deepEqual(readFileSync(dbPath), migrated);

  writeDatabase(db => {
    for (const migration of ['003', '004', '005']) {
      db.exec(readFileSync(new URL(`../database/migration-${migration}.sql`, import.meta.url), 'utf8'));
    }
    db.exec(`
      INSERT INTO enemy_events (round_id, occurred_at, kind, enemy_name, killer_steam_id)
      VALUES ('round-3', '2025-01-02', 'enemy_death', 'Test Enemy', '123');
      INSERT INTO weapon_events (round_id, occurred_at, player_steam_id, weapon, kind, damage)
      VALUES ('round-3', '2025-01-02', '123', 'Shotgun', 'shot', 0),
             ('round-3', '2025-01-02', '123', 'Shotgun', 'shot', 0),
             ('round-3', '2025-01-02', '123', 'Shotgun', 'gun_hit', 40),
             ('round-3', '2025-01-02', '123', 'Bat', 'melee_hit', 15);
    `);
  });
  const current = readFileSync(dbPath);
  await checkViewer(['--db', dbPath], '#aabbcc', {
    kills: [['Test Enemy', 1]],
    weapons: [
      { weapon: 'Shotgun', shots: 2, meleeHits: 0, damage: 40 },
      { weapon: 'Bat', shots: 0, meleeHits: 1, damage: 15 }
    ]
  });
  assert.deepEqual(readFileSync(dbPath), current);
} finally {
  rmSync(temp, { recursive: true });
}
