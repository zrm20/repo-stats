import { createElement as h, useEffect, useState } from 'react';
import { Box, Text, render, useApp, useInput, useStdout } from 'ink';
import { existsSync } from 'node:fs';
import { basename, join } from 'node:path';
import { sample, readDatabase } from './data.mjs';

const mint = '#9defc5';
const green = '#416258';
const money = new Intl.NumberFormat('en-US', { style: 'currency', currency: 'USD', maximumFractionDigits: 2, minimumFractionDigits: 0 });
const count = new Intl.NumberFormat('en-US');
const clean = value => String(value).replace(/[\x00-\x1f\x7f-\x9f]/g, ' ');
const crewKey = crew => JSON.stringify([...crew].sort());
const outcome = { completed: 'Cleared', failed: 'Failed', interrupted: 'Interrupted', open: 'Open', unknown: 'Unknown' };
const metricLabels = ['Damage dealt', 'Damage received', 'Kills', 'Deaths'];

function totals(rounds, player, combat) {
  const lines = [
    ['Rounds', rounds.length],
    ['Cleared', rounds.filter(round => round.outcome === 'completed').length]
  ];
  if (!player) lines.push(['Value lost', money.format(rounds.reduce((sum, round) => sum + round.loss, 0))]);
  if (combat) {
    const values = [0, 0, 0, 0];
    for (const round of rounds) {
      for (const [id, ...stats] of round.players) {
        if (!player || player === id) stats.forEach((value, index) => { values[index] += value; });
      }
    }
    metricLabels.forEach((label, index) => lines.push([label, count.format(values[index])]));
  }
  return lines;
}

function Panel({ title, active, width, children }) {
  return h(Box, {
    flexDirection: 'column', borderStyle: 'round', borderColor: active ? mint : green,
    paddingX: 1, width, flexGrow: width ? undefined : 1
  }, h(Text, { bold: true, color: mint }, title), children);
}

function listWindow(items, selected, limit, describe, active) {
  const start = Math.max(0, Math.min(selected - Math.floor(limit / 2), items.length - limit));
  return items.slice(start, start + limit).map((item, index) => {
    const current = start + index === selected;
    return h(Text, {
      key: start + index, wrap: 'truncate-end', color: current ? mint : undefined,
      bold: current, inverse: current && active
    }, (current ? '› ' : '  ') + describe(item));
  });
}

function Journal({ initial, load, source }) {
  const { exit } = useApp();
  const { stdout } = useStdout();
  const [size, setSize] = useState(() => [stdout.columns ?? 80, stdout.rows ?? 30]);
  useEffect(() => {
    const resize = () => setSize([stdout.columns ?? 80, stdout.rows ?? 30]);
    stdout.on('resize', resize);
    return () => stdout.off('resize', resize);
  }, [stdout]);
  const [data, setData] = useState(initial);
  const [status, setStatus] = useState('');
  const [kind, setKind] = useState('crew');
  const [subject, setSubject] = useState(0);
  const [runIndex, setRun] = useState(0);
  const [roundIndex, setRound] = useState(0);
  const [scope, setScope] = useState('Career');
  const [focus, setFocus] = useState(0);
  const [playersOpen, setPlayersOpen] = useState(false);
  const [playerOffset, setPlayerOffset] = useState(0);

  const label = id => {
    const name = data.names.get(id) ?? id;
    const duplicate = [...data.names].some(([otherId, otherName]) => id !== otherId && name === otherName);
    return clean(duplicate ? `${name} (${id})` : name);
  };
  const crews = new Map(data.runs.filter(run => run.crew.length)
    .map(run => [crewKey(run.crew), run.crew.map(label).sort().join(' + ')]));
  const subjects = kind === 'crew' ? [['', 'All crews'], ...crews] :
    [...new Set(data.runs.flatMap(run => run.crew))].map(id => [id, label(id)])
      .sort((a, b) => a[1].localeCompare(b[1]));
  const subjectIndex = Math.min(subject, Math.max(0, subjects.length - 1));
  const [selected, subjectLabel] = subjects[subjectIndex] ?? ['', 'No players recorded'];
  const player = kind === 'player' ? selected : '';
  const runs = data.runs.filter(run => kind === 'crew' ?
    !selected || crewKey(run.crew) === selected : run.crew.includes(player));
  const currentRun = Math.min(runIndex, Math.max(0, runs.length - 1));
  const run = runs[currentRun];
  const eligible = rounds => player ? rounds.filter(round => round.roster.includes(player)) : rounds;
  const rounds = eligible(run?.rounds ?? []);
  const currentRound = Math.min(roundIndex, Math.max(0, rounds.length - 1));
  const round = rounds[currentRound];
  const shown = scope === 'Career' ? eligible(runs.flatMap(item => item.rounds)) :
    scope === 'Run' ? rounds : round ? [round] : [];
  const playerRows = round ? (data.combat ? round.players : round.roster.map(id => [id]))
    .filter(([id]) => !player || id === player) : [];

  function chooseScope(next, pane) {
    setScope(next);
    setFocus(pane);
    setPlayersOpen(false);
    setPlayerOffset(0);
  }

  useInput((input, key) => {
    const command = input.toLowerCase();
    if (command === 'q') exit();
    if (command === 't' || command === 'p') {
      setKind(command === 't' ? 'crew' : 'player');
      setSubject(0);
      setRun(0);
      setRound(0);
      chooseScope('Career', 0);
    }
    if (command === 'c') chooseScope('Career', 1);
    if (command === 'r') chooseScope('Run', 2);
    if (command === 'l') chooseScope('Round', 2);
    if (key.escape) chooseScope(scope === 'Round' ? 'Run' : 'Career', 1);
    if (key.tab || key.leftArrow || key.rightArrow) {
      setFocus((focus + (key.shift || key.leftArrow ? 2 : 1)) % 3);
    }
    if (command === 'u') {
      try {
        setData(load());
        setStatus('Refreshed');
      } catch (error) {
        setStatus(clean(error.message));
      }
    }
    if (key.return) {
      if (focus === 0) chooseScope('Career', 1);
      if (focus === 1 && run) chooseScope('Run', 2);
      if (focus === 2 && round) {
        setScope('Round');
        setPlayersOpen(!playersOpen);
        setPlayerOffset(0);
      }
    }
    if (key.upArrow || key.downArrow) {
      const step = key.upArrow ? -1 : 1;
      const move = (index, items) => Math.max(0, Math.min(index + step, items.length - 1));
      if (focus === 0) {
        setSubject(move(subjectIndex, subjects));
        setRun(0);
        setRound(0);
        chooseScope('Career', 0);
      }
      if (focus === 1) {
        setRun(move(currentRun, runs));
        setRound(0);
        if (scope !== 'Career') chooseScope('Run', 1);
      }
      if (focus === 2) {
        setRound(move(currentRound, rounds));
        setPlayerOffset(0);
      }
    }
    if (key.pageUp || key.pageDown) {
      const step = key.pageUp ? -4 : 4;
      setPlayerOffset(Math.max(0, Math.min(playerOffset + step, Math.max(0, playerRows.length - 4))));
    }
  }, { isActive: Boolean(process.stdin.isTTY && stdout.isTTY) });

  const [columns, terminalRows] = size;
  const wide = columns >= 100;
  const allowance = Math.max(2, Math.min(7, Math.floor((terminalRows - 17) / (wide ? 1 : 3))));
  const scopeLabel = scope === 'Career' ? `${runs.length} ${runs.length === 1 ? 'run' : 'runs'}` :
    scope === 'Run' ? run?.date : round?.map;
  return h(Box, { flexDirection: 'column' },
    h(Text, { bold: true, color: mint }, 'R.E.P.O. / RUN JOURNAL'),
    h(Text, { dimColor: true, wrap: 'truncate-end' }, source + (status ? ' · ' + status : '')),
    h(Box, { flexDirection: wide ? 'row' : 'column' },
      h(Panel, { title: kind === 'crew' ? 'CREWS' : 'PLAYERS', active: focus === 0, width: wide ? '32%' : undefined },
        subjects.length ? listWindow(subjects, subjectIndex, allowance, item => item[1], focus === 0) : h(Text, {}, 'No players recorded')),
      h(Panel, { title: 'RUNS', active: focus === 1, width: wide ? '28%' : undefined },
        runs.length ? listWindow(runs, currentRun, allowance, item =>
          `${item.date}  ${clean(item.id.slice(0, 6))}  ${item.rounds.length}r`, focus === 1) : h(Text, {}, 'No matching runs')),
      h(Panel, { title: 'ROUNDS', active: focus === 2 },
        rounds.length ? listWindow(rounds, currentRound, allowance, item =>
          `${item.number}. ${clean(item.map)} · ${outcome[item.outcome] ?? 'Unknown'}`, focus === 2) : h(Text, {}, 'No matching rounds'))),
    h(Panel, { title: [scope.toUpperCase(), subjectLabel, scopeLabel].filter(Boolean).join(' / ') },
      h(Text, {}, totals(shown, player, data.combat).map(([name, value]) => `${name} ${value}`).join('  |  ')),
      scope === 'Round' && playersOpen ? h(Box, { flexDirection: 'column', marginTop: 1 },
        h(Text, { bold: true }, data.combat ? 'Player breakdown  [dealt / received / kills / deaths]' : 'Recorded round roster'),
        playerRows.length ? playerRows.slice(playerOffset, playerOffset + 4).map(([id, ...stats]) =>
          h(Text, { key: id, wrap: 'truncate-end' }, label(id) + (stats.length ? '  ' + stats.map(value => count.format(value)).join(' / ') : ''))) :
          h(Text, { dimColor: true }, 'No players recorded'),
        playerRows.length > 4 && h(Text, { dimColor: true }, `PgUp/PgDn · ${playerOffset + 1}–${Math.min(playerOffset + 4, playerRows.length)} of ${playerRows.length}`)) : null),
    h(Text, { dimColor: true }, 'Tab focus  ↑↓ move  Enter drill down / players  Esc back'),
    h(Text, { dimColor: true }, 'T crews  P players  C career  R run  L round  U refresh  Q quit'));
}

const args = process.argv.slice(2);
const usage = 'Usage: repo-stats-viewer [--db PATH | --sample | --help]';
if (args.length === 1 && ['--help', '-h'].includes(args[0])) {
  console.log(usage);
} else {
  try {
    const sampleMode = args.length === 1 && args[0] === '--sample';
    let dbPath;
    if (args.length === 2 && args[0] === '--db' && args[1] && !args[1].startsWith('--')) {
      dbPath = args[1];
    } else if (args.length === 0 && process.platform === 'win32' && process.env.LOCALAPPDATA) {
      dbPath = join(process.env.LOCALAPPDATA, 'RepoStats', 'stats.db');
    } else if (!sampleMode) {
      throw new Error(args.length === 0
        ? 'Provide a tracer database with --db PATH or use --sample.\n' + usage
        : usage);
    }
    const load = sampleMode ? sample : () => {
      if (!existsSync(dbPath)) {
        throw new Error(`No tracer database at ${clean(dbPath)}. Use --db PATH or --sample.`);
      }
      return readDatabase(dbPath);
    };
    const instance = render(h(Journal, {
      initial: load(), load, source: dbPath ? `SQLite / ${clean(basename(dbPath))} / read-only` : 'Sample data'
    }));
    if (process.stdin.isTTY && process.stdout.isTTY) await instance.waitUntilExit();
  } catch (error) {
    console.error('Could not open the journal: ' + error.message.split('\n').map(clean).join('\n'));
    process.exitCode = 1;
  }
}
