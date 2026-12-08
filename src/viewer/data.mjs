import { readFileSync } from 'node:fs';
import { DatabaseSync } from 'node:sqlite';

export function sample() {
  const { runs } = JSON.parse(readFileSync(new URL('./sample.json', import.meta.url), 'utf8'));
  return {
    names: new Map(runs.flatMap(run => run.crew.map(name => [name, name]))),
    combat: true,
    runs: runs.map(run => ({
      ...run,
      rounds: run.rounds.map((round, index) => ({
        ...round,
        number: index + 1,
        outcome: round.cleared ? 'completed' : 'failed',
        roster: round.players.map(([id]) => id)
      }))
    }))
  };
}

export function readDatabase(path) {
  const db = new DatabaseSync(path, { readOnly: true });
  try {
    db.exec('PRAGMA busy_timeout = 1000; BEGIN');
    const names = new Map(db.prepare('SELECT steam_id, display_name FROM players').all()
      .map(row => [row.steam_id, row.display_name || row.steam_id]));
    const rosters = new Map();
    for (const row of db.prepare('SELECT round_id, steam_id FROM round_players ORDER BY steam_id').iterate()) {
      if (!rosters.has(row.round_id)) rosters.set(row.round_id, []);
      rosters.get(row.round_id).push(row.steam_id);
    }
    const runs = new Map(db.prepare('SELECT id, started_at FROM runs ORDER BY started_at DESC, id').all()
      .map(row => [row.id, { id: row.id, date: row.started_at.slice(0, 10), crew: [], rounds: [] }]));
    for (const row of db.prepare(
      'SELECT id, run_id, round_number, level, outcome, ended_at, observed_value_loss ' +
      'FROM round_value_recaps ORDER BY run_id, round_number'
    ).iterate()) {
      runs.get(row.run_id).rounds.push({
        number: row.round_number,
        map: row.level,
        outcome: row.outcome ?? (row.ended_at ? 'unknown' : 'open'),
        loss: row.observed_value_loss,
        roster: rosters.get(row.id) ?? []
      });
    }
    for (const run of runs.values()) {
      run.crew = [...new Set(run.rounds.flatMap(round => round.roster))];
    }
    db.exec('COMMIT');
    return { names, runs: [...runs.values()], combat: false };
  } finally {
    db.close();
  }
}
