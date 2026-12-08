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

const scopes = { c: 'Career', r: 'Run', l: 'Round' };
const cleared = rounds => rounds.filter(round => round.outcome === 'completed').length;
const emptyCombat = () => metricLabels.map(() => 0);

function summarize(rounds) {
  const players = new Map();
  const team = emptyCombat();
  const unattributed = emptyCombat();
  for (const round of rounds) {
    for (const id of round.roster) {
      if (!players.has(id)) players.set(id, { rounds: 0, cleared: 0, combat: emptyCombat() });
      const player = players.get(id);
      player.rounds++;
      if (round.outcome === 'completed') player.cleared++;
    }
    for (const [id, ...values] of round.players ?? []) {
      const combat = round.roster.includes(id) ? players.get(id).combat : unattributed;
      values.forEach((value, index) => {
        team[index] += value;
        combat[index] += value;
      });
    }
  }
  return { players, team, unattributed };
}

function Panel({ title, children }) {
  return h(Box, { flexDirection: 'column', borderStyle: 'round', borderColor: green, paddingX: 1 },
    h(Text, { bold: true, color: mint, wrap: 'truncate-end' }, title), children);
}

function line(value, props = {}) {
  return h(Text, { wrap: 'truncate-end', ...props }, value);
}

function windowStart(length, index, limit) {
  return Math.max(0, Math.min(index - Math.floor(limit / 2), length - limit));
}

function Table({ headers, rows, index = -1, limit, footer = [], width, selectable = false }) {
  const start = windowStart(rows.length, index, limit);
  const visible = rows.slice(start, start + limit);
  const widths = headers.slice(1).map((header, column) => Math.max(header.length,
    ...[...visible, ...footer].map(row => row[column + 1].length)) + 1);
  const firstWidth = Math.max(1, width - widths.reduce((sum, value) => sum + value, 0));
  const rowLine = (cells, key, selected = false, heading = false) => h(Box, { key },
    h(Box, { width: firstWidth, flexShrink: 1 },
      line(cells[0], { color: selected || heading ? mint : undefined, bold: selected || heading })),
    widths.map((size, column) => h(Box, { key: column, width: size, flexShrink: 0, justifyContent: 'flex-end' },
      line(cells[column + 1], { color: selected || heading ? mint : undefined, bold: selected || heading }))));
  return h(Box, { flexDirection: 'column' },
    rowLine(headers, 'head', false, true),
    visible.map((row, offset) => {
      const selected = selectable && start + offset === index;
      const prefix = selectable ? (selected ? '> ' : '  ') : '';
      return rowLine([prefix + row[0], ...row.slice(1)], start + offset, selected);
    }),
    footer.map((row, offset) => rowLine(row, 'footer-' + offset, false, offset === footer.length - 1)),
    rows.length > limit && line(`${start + 1}-${Math.min(start + limit, rows.length)} of ${rows.length}`, { dimColor: true }));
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
  const [view, setView] = useState('Breakdown');
  const [scope, setScope] = useState('Career');
  const [crew, setCrew] = useState('');
  const [runId, setRunId] = useState('');
  const [roundNumber, setRoundNumber] = useState(0);
  const [selectedPlayer, setSelectedPlayer] = useState('');
  const [profilePlayer, setProfilePlayer] = useState('');
  const [profilePosition, setProfilePosition] = useState(0);
  const [returnToTable, setReturnToTable] = useState(null);
  const [picker, setPicker] = useState(null);
  const [pickerPosition, setPickerPosition] = useState(0);

  const label = id => {
    const name = data.names.get(id) ?? id;
    const duplicate = [...data.names].some(([otherId, otherName]) => id !== otherId && name === otherName);
    return clean(duplicate ? `${name} (${id})` : name);
  };
  const crews = new Map(data.runs.filter(run => run.crew.length)
    .map(run => [crewKey(run.crew), run.crew.map(label).sort().join(' + ')]));
  const runs = data.runs.filter(run => !crews.has(crew) || crewKey(run.crew) === crew);
  const run = runs.find(item => item.id === runId) ?? runs[0];
  const round = run?.rounds.find(item => item.number === roundNumber) ?? run?.rounds[0];
  const shown = scope === 'Career' ? runs.flatMap(item => item.rounds) :
    scope === 'Run' ? run?.rounds ?? [] : round ? [round] : [];
  const summary = summarize(shown);
  const playerIds = [...summary.players.keys()].sort((a, b) => label(a).localeCompare(label(b)));
  const comparisonIndex = Math.max(0, playerIds.indexOf(selectedPlayer));
  const profileIds = [...new Set(runs.flatMap(item => item.crew))].sort((a, b) => label(a).localeCompare(label(b)));
  const profileId = profileIds.includes(profilePlayer) ? profilePlayer : playerIds[comparisonIndex] ?? profileIds[0];
  const profile = summary.players.get(profileId);
  const [columns, terminalRows] = size;
  const limit = Math.max(1, terminalRows - 14);
  const formatRun = item => `Run ${clean(item.id.slice(0, 8))} / ${item.date}`;
  const formatRound = item => `${item.number}. ${clean(item.map)} / ${outcome[item.outcome] ?? 'Unknown'}`;
  const options = picker === 'Crew' ? [['', 'All crews'], ...crews] :
    picker === 'Run' ? runs.map(item => [item.id, formatRun(item)]) :
    (run?.rounds ?? []).map(item => [item.number, formatRound(item)]);
  const move = (index, step, length) => Math.max(0, Math.min(index + step, length - 1));

  function openPicker(name, position) {
    setPicker(name);
    setPickerPosition(Math.max(0, position));
  }

  function openProfile(fromTable) {
    if (fromTable && !playerIds.length) return;
    if (view === 'Breakdown') {
      setProfilePlayer(playerIds[comparisonIndex] ?? profilePlayer);
      setProfilePosition(0);
      setReturnToTable(fromTable ? { scope, runId, roundNumber, crew } : null);
      setView('Player Profile');
    }
  }

  function openBreakdown() {
    if (returnToTable) {
      setScope(returnToTable.scope);
      setRunId(returnToTable.runId);
      setRoundNumber(returnToTable.roundNumber);
      setCrew(returnToTable.crew);
    }
    setReturnToTable(null);
    setView('Breakdown');
  }

  useInput((input, key) => {
    const command = input.toLowerCase();
    if (command === 'q') {
      exit();
      return;
    }

    if (picker) {
      if (key.escape) setPicker(null);
      if (key.upArrow || key.downArrow) {
        setPickerPosition(move(pickerPosition, key.upArrow ? -1 : 1, options.length));
      }
      if (key.return && options[pickerPosition]) {
        const [value] = options[pickerPosition];
        if (picker === 'Crew') {
          setCrew(value);
          setRunId('');
          setRoundNumber(0);
        } else if (picker === 'Run') {
          setRunId(value);
          setRoundNumber(0);
        } else {
          setRoundNumber(value);
        }
        setProfilePosition(0);
        setPicker(null);
      }
      return;
    }

    if (command === 'b') {
      setReturnToTable(null);
      setView('Breakdown');
    } else if (command === 'p' || (view === 'Breakdown' && key.return)) {
      openProfile(key.return);
    } else if (key.escape && view === 'Player Profile') {
      openBreakdown();
    } else if (Object.hasOwn(scopes, command)) {
      setScope(scopes[command]);
      setProfilePosition(0);
    } else if (command === 's' && scope !== 'Career') {
      if (scope === 'Run') openPicker('Run', runs.indexOf(run));
      else openPicker('Round', run?.rounds.indexOf(round) ?? 0);
    } else if (command === 't' && view === 'Breakdown') {
      openPicker('Crew', ['', ...crews.keys()].indexOf(crew));
    } else if (command === 'u') {
      try {
        setData(load());
        setStatus('Refreshed');
      } catch (error) {
        setStatus(clean(error.message));
      }
    } else if (view === 'Player Profile' && (key.leftArrow || key.rightArrow)) {
      setProfilePlayer(profileIds[move(profileIds.indexOf(profileId), key.leftArrow ? -1 : 1, profileIds.length)]);
      setProfilePosition(0);
    } else if (key.upArrow || key.downArrow || key.pageUp || key.pageDown) {
      const step = key.upArrow ? -1 : key.downArrow ? 1 : key.pageUp ? -limit : limit;
      if (view === 'Breakdown') {
        setSelectedPlayer(playerIds[move(comparisonIndex, step, playerIds.length)]);
      } else {
        const length = scope === 'Career' ? runs.filter(item => item.crew.includes(profileId)).length : profile?.rounds ?? 0;
        setProfilePosition(move(profilePosition, step, length));
      }
    }
  }, { isActive: Boolean(process.stdin.isTTY && stdout.isTTY) });

  const participationHeaders = columns < 52 ? ['Played', 'Clear'] : ['Rounds', 'Cleared'];
  const combatHeaders = columns < 60 ? ['Dealt', 'Taken', 'Kills', 'Deaths'] : ['Dmg dealt', 'Dmg taken', 'Kills', 'Deaths'];
  const comparisonHeaders = ['Player', ...participationHeaders, ...(data.combat ? combatHeaders : [])];
  const comparison = playerIds.map(id => {
    const player = summary.players.get(id);
    return [label(id), count.format(player.rounds), count.format(player.cleared),
      ...(data.combat ? player.combat.map(value => count.format(value)) : [])];
  });
  const showUnattributed = data.combat && summary.unattributed.some(Boolean);
  const comparisonFooter = [
    ...(showUnattributed ? [['Unattributed', '-', '-', ...summary.unattributed.map(value => count.format(value))]] : []),
    ['Team total', count.format(shown.length), count.format(cleared(shown)),
      ...(data.combat ? summary.team.map(value => count.format(value)) : [])]
  ];
  const loss = money.format(shown.reduce((sum, item) => sum + item.loss, 0));
  const history = scope === 'Career' ? runs.filter(item => item.crew.includes(profileId))
    .map(item => [formatRun(item), item.rounds]) :
    shown.filter(item => item.roster.includes(profileId)).map(item => [formatRound(item), [item]]);
  const historyRows = history.map(([name, items]) => {
    const stats = summarize(items).players.get(profileId);
    return [name, ...(scope === 'Career' ? [count.format(stats.rounds), count.format(stats.cleared)] : []),
      ...(data.combat ? stats.combat.map(value => count.format(value)) : [])];
  });
  const sourceLine = source + (status ? ' / ' + status : '');
  const location = scope === 'Career' ? `${runs.length} ${runs.length === 1 ? 'run' : 'runs'}` :
    [run ? formatRun(run) : 'No matching runs', ...(scope === 'Round' ? [round ? formatRound(round) : 'No matching rounds'] : [])].join(' / ');
  const views = view === 'Breakdown' ? '[B Breakdown]  P Player Profile' : 'B Breakdown  [P Player Profile]';
  const scopeLine = Object.entries(scopes).map(([key, name]) => {
    const entry = `${key.toUpperCase()} ${name}`;
    return scope === name ? `[${entry}]` : entry;
  }).join('  ');
  const pickerStart = windowStart(options.length, pickerPosition, limit);

  return h(Box, { flexDirection: 'column' },
    line('R.E.P.O. STATS', { bold: true, color: mint }),
    line(views, { bold: true }),
    line(scopeLine + (scope === 'Career' ? '' : `   S Change ${scope.toLowerCase()}`)),
    line(location),
    line(sourceLine, { dimColor: true }),
    picker ? h(Panel, { title: `Choose ${picker.toLowerCase()}` },
      options.length ? options.slice(pickerStart, pickerStart + limit).map(([, name], index) =>
        line((pickerStart + index === pickerPosition ? '> ' : '  ') + name,
          { key: pickerStart + index, color: pickerStart + index === pickerPosition ? mint : undefined })) :
        line(`No ${picker.toLowerCase()}s available`),
      line('Up/Down Select   Enter Apply   Esc Cancel', { dimColor: true })) :
      view === 'Breakdown' ? h(Panel, { title: `${crews.get(crew) ?? 'All crews'} / T Change crew` },
        line(`Value lost ${loss}`, { bold: true }),
        !comparison.length && line('No players recorded', { dimColor: true }),
        h(Table, {
          headers: comparisonHeaders, rows: comparison, index: comparisonIndex, limit: Math.max(1, limit - Number(showUnattributed)),
          width: columns - 4, footer: comparisonFooter, selectable: true
        })) :
        h(Panel, { title: profileId ? label(profileId) : 'No players recorded' },
          profile ? line(`${count.format(profile.rounds)} played / ${count.format(profile.cleared)} cleared`, { bold: true }) :
            profileId && line('No rounds recorded for this player in this scope', { dimColor: true }),
          profile && data.combat && h(Text, {}, metricLabels.map((name, index) =>
            `${name} ${count.format(profile.combat[index])}`).join('  /  ')),
          historyRows.length > 0 && h(Table, {
            headers: [scope === 'Career' ? 'Run' : 'Round',
              ...(scope === 'Career' ? participationHeaders : []), ...(data.combat ? combatHeaders : [])],
            rows: historyRows, index: Math.min(profilePosition, historyRows.length - 1), limit, width: columns - 4
          })),
    !picker && line(view === 'Breakdown' ? 'Up/Down Select player   Enter Open profile' :
      'Left/Right Switch player   Up/Down History   Esc Breakdown', { dimColor: true }),
    line('U Refresh   Q Quit', { dimColor: true }));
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
