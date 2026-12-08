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
      soloLoss: { runs: 0, events: 0, value: 0 }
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
    for (const row of db.prepare(`
      SELECT round_id, last_grabber_id AS player, MAX(occurred_at) AS lastPlayed,
             SUM(CASE WHEN kind = 'valuable_loss' THEN amount ELSE 0 END) AS value,
             SUM(CASE WHEN kind = 'valuable_loss' THEN 1 ELSE 0 END) AS events
      FROM events GROUP BY round_id, last_grabber_id
    `).iterate()) {
      activity.set(row.round_id, latest(activity.get(row.round_id), row.lastPlayed));
      if (row.player && row.events) {
        if (!grabbers.has(row.round_id)) grabbers.set(row.round_id, new Map());
        grabbers.get(row.round_id).set(row.player, { value: row.value, events: row.events });
      }
    }
    if (hasCombat && db.prepare("SELECT 1 FROM sqlite_schema WHERE name = 'enemy_events'").get()) {
      for (const row of db.prepare('SELECT round_id, MAX(occurred_at) AS lastPlayed FROM enemy_events GROUP BY round_id').iterate()) {
        activity.set(row.round_id, latest(activity.get(row.round_id), row.lastPlayed));
      }
    }

    const ranking = entries => [...entries].sort(([a, countA], [b, countB]) => countB - countA || a.localeCompare(b));
    function summarize(rounds) {
      const kills = new Map();
      const deaths = new Map();
      const participation = new Map();
      let value = 0;
      let events = 0;
      let cleared = 0;
      for (const round of rounds) {
        value += round.value;
        events += round.events;
        cleared += Number(round.outcome === 'completed');
        for (const id of round.members) {
          if (!participation.has(id)) participation.set(id, { rounds: 0, value: 0, events: 0 });
          const player = participation.get(id);
          const losses = grabbers.get(round.id)?.get(id);
          player.rounds++;
          player.value += losses?.value ?? 0;
          player.events += losses?.events ?? 0;
        }
        for (const event of combat.get(round.id) ?? []) {
          const name = event.enemy_name || 'Unknown';
          if (event.enemy_deaths) kills.set(name, (kills.get(name) ?? 0) + event.enemy_deaths);
          if (event.player_kills) deaths.set(name, (deaths.get(name) ?? 0) + event.player_kills);
        }
      }
      return { value, events, cleared, players: Object.fromEntries(participation), kills: ranking(kills), deaths: ranking(deaths) };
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
      const members = Object.keys(stats.players).sort();
      if (!members.length) continue;
      const id = JSON.stringify(members);
      if (!crews.has(id)) crews.set(id, {
        id, members, runs: 0, rounds: 0, cleared: 0, value: 0, events: 0,
        participation: new Map(members.map(member => [member, 0])),
        kills: new Map(), deaths: new Map()
      });
      const crew = crews.get(id);
      crew.runs++;
      crew.rounds += run.rounds.length;
      crew.cleared += stats.cleared;
      crew.value += stats.value;
      crew.events += stats.events;
      if (members.length === 1) {
        const soloLoss = players.get(members[0]).soloLoss;
        soloLoss.runs++;
        soloLoss.value += stats.value;
        soloLoss.events += stats.events;
      }
      for (const member of members) {
        const player = players.get(member);
        const rounds = stats.players[member].rounds;
        player.runs++;
        player.rounds += rounds;
        crew.participation.set(member, crew.participation.get(member) + rounds);
      }
      for (const [name, n] of stats.kills) crew.kills.set(name, (crew.kills.get(name) ?? 0) + n);
      for (const [name, n] of stats.deaths) crew.deaths.set(name, (crew.deaths.get(name) ?? 0) + n);
    }
    db.exec('COMMIT');
    return {
      hasCombat,
      players: [...players.values()].sort((a, b) => a.name.localeCompare(b.name) || a.id.localeCompare(b.id)),
      crews: [...crews.values()].map(crew => ({
        ...crew, participation: Object.fromEntries(crew.participation),
        kills: ranking(crew.kills), deaths: ranking(crew.deaths)
      })).sort((a, b) => b.runs - a.runs || a.id.localeCompare(b.id)),
      runs: runDetails
    };
  } finally {
    db.close();
  }
}

function latest(...timestamps) {
  return timestamps.filter(Boolean).sort().at(-1);
}
