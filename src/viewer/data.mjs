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
      SELECT r.run_id, r.id, r.outcome, r.observed_value_loss AS value, r.value_loss_events AS events,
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

    const crews = new Map();
    for (const rounds of runs.values()) {
      const members = [...new Set([...rounds.values()].flatMap(round => round.members))].sort();
      if (!members.length) continue;
      const id = JSON.stringify(members);
      if (!crews.has(id)) crews.set(id, {
        id, members, runs: 0, rounds: 0, cleared: 0, value: 0, events: 0,
        participation: new Map(members.map(member => [member, 0])),
        kills: new Map(), deaths: new Map()
      });
      const crew = crews.get(id);
      const soloLoss = members.length === 1 ? players.get(members[0]).soloLoss : null;
      crew.runs++;
      if (soloLoss) soloLoss.runs++;
      for (const member of members) players.get(member).runs++;
      for (const round of rounds.values()) {
        crew.rounds++;
        crew.cleared += Number(round.outcome === 'completed');
        crew.value += round.value;
        crew.events += round.events;
        if (soloLoss) {
          soloLoss.value += round.value;
          soloLoss.events += round.events;
        }
        for (const member of round.members) {
          players.get(member).rounds++;
          crew.participation.set(member, crew.participation.get(member) + 1);
        }
        for (const event of combat.get(round.id) ?? []) {
          const name = event.enemy_name || 'Unknown';
          if (event.enemy_deaths) crew.kills.set(name, (crew.kills.get(name) ?? 0) + event.enemy_deaths);
          if (event.player_kills) crew.deaths.set(name, (crew.deaths.get(name) ?? 0) + event.player_kills);
        }
      }
    }
    db.exec('COMMIT');
    const ranking = entries => [...entries].sort(([a, countA], [b, countB]) => countB - countA || a.localeCompare(b));
    return {
      hasCombat,
      players: [...players.values()].sort((a, b) => a.name.localeCompare(b.name) || a.id.localeCompare(b.id)),
      crews: [...crews.values()].map(crew => ({
        ...crew, participation: Object.fromEntries(crew.participation),
        kills: ranking(crew.kills), deaths: ranking(crew.deaths)
      })).sort((a, b) => b.runs - a.runs || a.id.localeCompare(b.id))
    };
  } finally {
    db.close();
  }
}
