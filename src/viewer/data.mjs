import { DatabaseSync } from 'node:sqlite';

export function readProfiles(path) {
  const db = new DatabaseSync(path, { readOnly: true });
  try {
    db.exec('PRAGMA busy_timeout = 1000; BEGIN');
    const color = db.prepare("SELECT 1 FROM pragma_table_info('players') WHERE name = 'last_color'").get();
    const players = new Map(db.prepare(
      'SELECT steam_id AS id, display_name AS name, ' + (color ? 'last_color' : 'NULL') + ' AS color FROM players'
    ).all().map(row => [row.id, {
      ...row, name: row.name || row.id, rounds: 0, runs: 0,
      loss: { events: 0, value: 0 }, kills: new Map(), deaths: new Map(), weapons: new Map()
    }]));
    const runs = new Map();
    for (const row of db.prepare(`
      SELECT r.run_id, r.id, r.round_number AS number, r.level, r.started_at AS startedAt,
             r.ended_at AS endedAt, r.outcome, r.observed_value_loss AS value, r.value_loss_events AS events,
             p.steam_id
      FROM round_value_recaps r LEFT JOIN round_players p ON p.round_id = r.id
      ORDER BY r.run_id, r.round_number, p.steam_id
    `).iterate()) {
      if (!runs.has(row.run_id)) runs.set(row.run_id, new Map());
      const rounds = runs.get(row.run_id);
      if (!rounds.has(row.id)) rounds.set(row.id, { ...row, members: [] });
      if (row.steam_id) rounds.get(row.id).members.push(row.steam_id);
    }
    const hasCombat = !!db.prepare("SELECT 1 FROM sqlite_schema WHERE name = 'round_enemy_recaps' AND type = 'view'").get();
    const combat = new Map();
    if (hasCombat) {
      for (const row of db.prepare('SELECT * FROM round_enemy_recaps').iterate()) {
        if (!combat.has(row.round_id)) combat.set(row.round_id, []);
        combat.get(row.round_id).push(row);
      }
    }

    const activity = new Map();
    const grabbers = new Map();
    const unattributedLosses = new Map();
    for (const row of db.prepare(`
      SELECT round_id, last_grabber_id AS player, MAX(occurred_at) AS lastPlayed,
             SUM(CASE WHEN kind = 'valuable_loss' THEN amount ELSE 0 END) AS value,
             SUM(CASE WHEN kind = 'valuable_loss' THEN 1 ELSE 0 END) AS events
      FROM events GROUP BY round_id, last_grabber_id
    `).iterate()) {
      activity.set(row.round_id, latest(activity.get(row.round_id), row.lastPlayed));
      if (!row.player && row.events) unattributedLosses.set(row.round_id, { value: row.value, events: row.events });
      if (row.player && row.events) {
        if (!grabbers.has(row.round_id)) grabbers.set(row.round_id, new Map());
        grabbers.get(row.round_id).set(row.player, { value: row.value, events: row.events });
        const loss = players.get(row.player)?.loss;
        if (loss) {
          loss.value += row.value;
          loss.events += row.events;
        }
      }
    }
    if (hasCombat && db.prepare("SELECT 1 FROM sqlite_schema WHERE name = 'enemy_events'").get()) {
      for (const row of db.prepare('SELECT round_id, MAX(occurred_at) AS lastPlayed FROM enemy_events GROUP BY round_id').iterate()) {
        activity.set(row.round_id, latest(activity.get(row.round_id), row.lastPlayed));
      }
    }

    const ranking = entries => [...entries].sort(([a, countA], [b, countB]) => countB - countA || a.localeCompare(b));
    const hasVictims = !!db.prepare("SELECT 1 FROM pragma_table_info('enemy_events') WHERE name = 'victim_steam_id'").get();
    const victimDeaths = new Map();
    if (hasVictims) {
      for (const row of db.prepare(`
        SELECT round_id, victim_steam_id, COALESCE(NULLIF(enemy_name, ''), 'Unknown') AS cause, COUNT(*) AS deaths
        FROM enemy_events WHERE kind = 'player_death' AND victim_steam_id IS NOT NULL
        GROUP BY round_id, victim_steam_id, cause
      `).iterate()) {
        if (!victimDeaths.has(row.round_id)) victimDeaths.set(row.round_id, new Map());
        const victims = victimDeaths.get(row.round_id);
        if (!victims.has(row.victim_steam_id)) victims.set(row.victim_steam_id, new Map());
        victims.get(row.victim_steam_id).set(row.cause, row.deaths);
        const career = players.get(row.victim_steam_id)?.deaths;
        if (career) career.set(row.cause, (career.get(row.cause) ?? 0) + row.deaths);
      }
    }
    const roundKills = new Map();
    if (db.prepare("SELECT 1 FROM pragma_table_info('enemy_events') WHERE name = 'killer_steam_id'").get()) {
      for (const row of db.prepare(`
        SELECT round_id, killer_steam_id AS player, COALESCE(NULLIF(enemy_name, ''), 'Unknown') AS enemy,
               COUNT(*) AS kills
        FROM enemy_events WHERE kind = 'enemy_death' AND killer_steam_id IS NOT NULL
        GROUP BY round_id, player, enemy
      `).iterate()) {
        if (!roundKills.has(row.round_id)) roundKills.set(row.round_id, []);
        roundKills.get(row.round_id).push(row);
        const career = players.get(row.player)?.kills;
        if (career) career.set(row.enemy, (career.get(row.enemy) ?? 0) + row.kills);
      }
    }
    const roundWeapons = new Map();
    if (db.prepare("SELECT 1 FROM sqlite_schema WHERE name = 'weapon_events' AND type = 'table'").get()) {
      for (const row of db.prepare(`
        SELECT round_id, player_steam_id AS player, weapon,
               SUM(kind = 'shot') AS shots, SUM(kind = 'melee_hit') AS meleeHits,
               SUM(damage) AS damage, MAX(occurred_at) AS lastPlayed
        FROM weapon_events GROUP BY round_id, player_steam_id, weapon
      `).iterate()) {
        if (!roundWeapons.has(row.round_id)) roundWeapons.set(row.round_id, []);
        roundWeapons.get(row.round_id).push(row);
        activity.set(row.round_id, latest(activity.get(row.round_id), row.lastPlayed));
        const player = players.get(row.player);
        if (player) addWeapon(player.weapons, row);
      }
    }
    function summarize(rounds) {
      const kills = new Map();
      const deaths = new Map();
      const participation = new Map();
      const weapons = new Map();
      let value = 0;
      let events = 0;
      let cleared = 0;
      const unattributedLoss = { value: 0, events: 0 };
      for (const round of rounds) {
        value += round.value;
        events += round.events;
        const unassigned = unattributedLosses.get(round.id);
        unattributedLoss.value += unassigned?.value ?? 0;
        unattributedLoss.events += unassigned?.events ?? 0;
        cleared += Number(round.outcome === 'completed');
        const losses = grabbers.get(round.id);
        const victims = victimDeaths.get(round.id);
        const members = new Set(round.members);
        const weaponEvents = roundWeapons.get(round.id) ?? [];
        const creditedKills = roundKills.get(round.id) ?? [];
        const observedPlayers = new Set([...members, ...(losses?.keys() ?? []), ...(victims?.keys() ?? []),
          ...weaponEvents.map(event => event.player).filter(Boolean), ...creditedKills.map(event => event.player)]);
        for (const id of observedPlayers) {
          if (!participation.has(id)) participation.set(id, {
            rounds: 0, value: 0, events: 0, kills: new Map(), deaths: new Map(), weapons: new Map()
          });
          const player = participation.get(id);
          const loss = losses?.get(id);
          player.rounds += Number(members.has(id));
          player.value += loss?.value ?? 0;
          player.events += loss?.events ?? 0;
          for (const [cause, n] of victims?.get(id) ?? []) {
            player.deaths.set(cause, (player.deaths.get(cause) ?? 0) + n);
          }
        }
        for (const row of creditedKills) {
          const kills = participation.get(row.player).kills;
          kills.set(row.enemy, (kills.get(row.enemy) ?? 0) + row.kills);
        }
        for (const row of weaponEvents) {
          addWeapon(weapons, row);
          if (row.player) addWeapon(participation.get(row.player).weapons, row);
        }
        for (const event of combat.get(round.id) ?? []) {
          const name = event.enemy_name || 'Unknown';
          if (event.enemy_deaths) kills.set(name, (kills.get(name) ?? 0) + event.enemy_deaths);
          if (event.player_kills) deaths.set(name, (deaths.get(name) ?? 0) + event.player_kills);
        }
      }
      const players = Object.fromEntries([...participation].map(([id, player]) => [
        id, { ...player, kills: ranking(player.kills), deaths: ranking(player.deaths), weapons: weaponRows(player.weapons) }
      ]));
      return { value, events, cleared, unattributedLoss, players, kills: ranking(kills), deaths: ranking(deaths),
        weapons: weaponRows(weapons) };
    }
    const runDetails = db.prepare('SELECT id, started_at AS startedAt, ended_at AS endedAt, outcome FROM runs').all()
      .map(run => {
        const rounds = [...(runs.get(run.id)?.values() ?? [])];
        const lastPlayed = rounds.reduce((time, round) => latest(time, round.startedAt, round.endedAt, activity.get(round.id)),
          latest(run.startedAt, run.endedAt));
        return {
          ...run, lastPlayed, currentLevel: rounds.at(-1)?.level ?? null, stats: summarize(rounds),
          rounds: rounds.map(round => ({
            id: round.id, number: round.number, level: round.level, outcome: round.outcome, stats: summarize([round])
          }))
        };
      }).sort((a, b) => b.lastPlayed.localeCompare(a.lastPlayed) || b.startedAt.localeCompare(a.startedAt) || a.id.localeCompare(b.id));
    const crews = new Map();
    for (const run of runDetails) {
      const { stats } = run;
      const members = Object.keys(stats.players).filter(id => stats.players[id].rounds > 0).sort();
      if (!members.length) continue;
      const id = JSON.stringify(members);
      if (!crews.has(id)) crews.set(id, {
        id, members, runs: 0, rounds: 0, cleared: 0, value: 0, events: 0,
        unattributedLoss: { value: 0, events: 0 },
        participation: new Map(members.map(member => [member, 0])), playerKills: new Map(), playerValueLost: new Map(),
        kills: new Map(), deaths: new Map(), weapons: new Map()
      });
      const crew = crews.get(id);
      crew.runs++;
      crew.rounds += run.rounds.length;
      crew.cleared += stats.cleared;
      crew.value += stats.value;
      crew.events += stats.events;
      crew.unattributedLoss.value += stats.unattributedLoss.value;
      crew.unattributedLoss.events += stats.unattributedLoss.events;
      for (const member of members) {
        const player = players.get(member);
        const rounds = stats.players[member].rounds;
        player.runs++;
        player.rounds += rounds;
        crew.participation.set(member, crew.participation.get(member) + rounds);
      }
      for (const [id, player] of Object.entries(stats.players)) {
        const kills = player.kills.reduce((sum, [, n]) => sum + n, 0);
        if (kills) crew.playerKills.set(id, (crew.playerKills.get(id) ?? 0) + kills);
        if (player.events) crew.playerValueLost.set(id, (crew.playerValueLost.get(id) ?? 0) + player.value);
      }
      for (const [name, n] of stats.kills) crew.kills.set(name, (crew.kills.get(name) ?? 0) + n);
      for (const [name, n] of stats.deaths) crew.deaths.set(name, (crew.deaths.get(name) ?? 0) + n);
      for (const row of stats.weapons) addWeapon(crew.weapons, row);
    }
    db.exec('COMMIT');
    return {
      hasCombat,
      players: [...players.values()].map(player => ({
        ...player, kills: ranking(player.kills), deaths: ranking(player.deaths), weapons: weaponRows(player.weapons)
      }))
        .sort((a, b) => a.name.localeCompare(b.name) || a.id.localeCompare(b.id)),
      crews: [...crews.values()].map(crew => ({
        ...crew, participation: Object.fromEntries(crew.participation), playerKills: Object.fromEntries(crew.playerKills),
        playerValueLost: Object.fromEntries(crew.playerValueLost),
        kills: ranking(crew.kills), deaths: ranking(crew.deaths), weapons: weaponRows(crew.weapons)
      })).sort((a, b) => b.runs - a.runs || a.id.localeCompare(b.id)),
      runs: runDetails
    };
  } finally {
    db.close();
  }
}

function addWeapon(totals, { weapon, shots, meleeHits, damage }) {
  if (!totals.has(weapon)) totals.set(weapon, { weapon, shots: 0, meleeHits: 0, damage: 0 });
  const row = totals.get(weapon);
  row.shots += shots;
  row.meleeHits += meleeHits;
  row.damage += damage;
}

function weaponRows(totals) {
  return [...totals.values()].sort((a, b) => b.damage - a.damage || a.weapon.localeCompare(b.weapon));
}

function latest(...timestamps) {
  return timestamps.filter(Boolean).sort().at(-1);
}
