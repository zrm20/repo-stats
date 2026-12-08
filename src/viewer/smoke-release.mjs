import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { mkdirSync, mkdtempSync, readFileSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { DatabaseSync } from 'node:sqlite';

const launcher = resolve(process.argv[2]);
const windows = process.platform === 'win32';
const temp = mkdtempSync(join(tmpdir(), 'repo-stats viewer-'));
const dbDirectory = join(temp, 'RepoStats');
const dbPath = join(dbDirectory, 'stats.db');

function run(args, expectedExitCode = 0) {
  const command = windows ? process.env.ComSpec : launcher;
  const commandArgs = windows
    ? ['/d', '/s', '/c', `""${launcher}" ${args.map(arg => `"${arg}"`).join(' ')}"`]
    : args;
  const result = spawnSync(command, commandArgs, {
    cwd: temp,
    encoding: 'utf8',
    env: { ...process.env, LOCALAPPDATA: temp, PATH: '' },
    timeout: 15000,
    windowsVerbatimArguments: windows
  });
  if (result.error) throw result.error;
  assert.equal(result.status, expectedExitCode, result.stdout + result.stderr);
  return result.stdout + result.stderr;
}

try {
  mkdirSync(dbDirectory);
  const db = new DatabaseSync(dbPath);
  try {
    db.exec(readFileSync(new URL('../database/schema.sql', import.meta.url), 'utf8'));
    db.exec(`
      INSERT INTO players VALUES ('123', 'Test Player');
      INSERT INTO runs (id, started_at) VALUES ('run-1', '2025-01-01');
      INSERT INTO rounds VALUES ('round-1', 'run-1', 1, 'Test Map', '2025-01-01', '2025-01-01', 'completed');
      INSERT INTO round_players VALUES ('round-1', '123');
      INSERT INTO events (round_id, occurred_at, kind, amount) VALUES ('round-1', '2025-01-01', 'valuable_loss', 1234);
    `);
  } finally {
    db.close();
  }

  const before = readFileSync(dbPath);
  assert.match(run(['--help']), /Usage:/);
  assert.match(run(['--sample']), /Sample data/);
  assert.match(run(['--db', dbPath]), /Value lost \$1,234/);
  assert.match(run(['--db', join(temp, 'missing.db')], 1), /No tracer database/);
  if (windows) {
    assert.match(run([]), /Value lost \$1,234/);
  } else {
    assert.match(run([], 1), /Provide a tracer database/);
  }
  assert.deepEqual(readFileSync(dbPath), before);

  const migratedDb = new DatabaseSync(dbPath);
  try {
    migratedDb.exec(readFileSync(new URL('../database/migration-001.sql', import.meta.url), 'utf8'));
  } finally {
    migratedDb.close();
  }

  const migrated = readFileSync(dbPath);
  assert.match(run(['--db', dbPath]), /Value lost \$1,234/);
  assert.deepEqual(readFileSync(dbPath), migrated);
} finally {
  rmSync(temp, { recursive: true });
}
