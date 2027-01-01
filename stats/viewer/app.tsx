import { useEffect, useState } from 'react';
import { createRoot } from 'react-dom/client';
import type { CSSProperties, ReactNode } from 'react';
import './app.css';

type Ranking = [name: string, count: number][];
type WeaponStats = { weapon: string; shots: number; meleeHits: number; damage: number };
type ValueLoss = { events: number; value: number };
type Player = {
  id: string; name: string; color: string | null; runs: number; rounds: number;
  loss: { events: number; value: number }; kills: Ranking; deaths: Ranking; weapons: WeaponStats[];
};
type Crew = {
  id: string; members: string[]; runs: number; rounds: number; cleared: number;
  value: number; events: number; participation: Record<string, number>; playerKills: Record<string, number>; kills: Ranking; deaths: Ranking;
  playerValueLost: Record<string, number>;
  unattributedLoss: ValueLoss;
  weapons: WeaponStats[];
};
type Profiles = { players: Player[]; crews: Crew[]; hasCombat: boolean; runs: Run[] };


const count = new Intl.NumberFormat('en-US');
const money = new Intl.NumberFormat('en-US', {
  style: 'currency', currency: 'USD', minimumFractionDigits: 0, maximumFractionDigits: 2
});
const unavailable = '—';

function Metric({ label, value, detail }: { label: string; value: ReactNode; detail: string }) {
  return <div className="metric"><dt>{label}</dt><dd>{value}</dd><small>{detail}</small></div>;
}

function Table({ title, columns, rows, empty, footer }: {
  title: string; columns: string[]; rows?: ReactNode[][]; empty?: string; footer?: ReactNode[];
}) {
  return <section className="panel">
    <h2>{title}</h2>
    {rows?.length || footer ? <div className="table-scroll">
      <table aria-label={title}>
        <thead><tr>{columns.map(column => <th key={column} scope="col">{column}</th>)}</tr></thead>
        <tbody>{rows?.map(([label, ...cells], index) => <tr key={index}>
          <th scope="row">{label}</th>{cells.map((cell, i) => <td key={i}>{cell}</td>)}
        </tr>)}</tbody>
        {footer && <tfoot><tr><th scope="row">{footer[0]}</th>
          {footer.slice(1).map((cell, i) => <td key={i}>{cell}</td>)}
        </tr></tfoot>}
      </table>
    </div> : <p className="empty">{empty}</p>}
    {footer && empty && <p className="empty">{empty}</p>}
  </section>;
}

function WeaponsTable({ weapons }: { weapons: WeaponStats[] }) {
  return <Table title="Weapons used" columns={['Weapon', 'Shots fired', 'Melee hits', 'Enemy damage']}
    rows={weapons.map(({ weapon, shots, meleeHits, damage }) => [
      weapon, count.format(shots), count.format(meleeHits), count.format(damage)
    ])} empty="No weapon events recorded." />;
}

function Profile({ title, player, crew, players, hasCombat }: {
  title: string; player?: Player; crew?: Crew; players: Map<string, Player>; hasCombat: boolean;
}) {
  const killRanking = player?.kills ?? crew?.kills;
  const deathRanking = player?.deaths ?? crew?.deaths;
  const kills = total(killRanking ?? []);
  const deaths = total(deathRanking ?? []);
  const topKill = killRanking?.[0];
  const uncreditedKills = crew ? kills - Object.values(crew.playerKills).reduce((sum, value) => sum + value, 0) : 0;
  const topDeath = deathRanking?.[0];
  const combatNote = crew
    ? hasCombat ? 'No events recorded' : 'Combat history unavailable'
    : 'No attributed kills recorded';
  const rankingRows = (ranking?: Ranking) => ranking?.map(([name, value]) => [name, count.format(value)]);
  const color = player?.color && /^#[0-9a-f]{6}$/i.test(player.color) ? player.color : undefined;
  const runs = player?.runs ?? crew?.runs ?? 0;
  const rounds = player?.rounds ?? crew?.rounds ?? 0;
  const loss = player?.loss ?? crew;

  return <article id="profile" aria-labelledby="profile-title">
    <header className="profile-header">
      <div className="emblem" aria-hidden="true" style={{ '--player-color': color } as CSSProperties}><i /><i /></div>
      <div>
        <p className="scope">{crew ? 'Crew profile · Exact lineup' : 'Player profile · Career'}</p>
        <h1 id="profile-title">{title}</h1>
        <p className="activity">{count.format(runs)} {runs === 1 ? 'run' : 'runs'} <span> / </span>
          {count.format(rounds)} {rounds === 1 ? 'round' : 'rounds'}
          {crew && <> <span> / </span> {count.format(crew.cleared)} cleared</>}
        </p>
      </div>
    </header>
    <dl className="metrics">
      <Metric label="Kill/death ratio" value={deaths && (crew || kills) ? (kills / deaths).toFixed(2) : unavailable}
        detail={hasCombat ? `${count.format(kills)} ${player ? 'credited kills' : 'kills'} / ${count.format(deaths)} deaths` : combatNote} />
      <Metric label="Most killed enemy" value={topKill?.[0] ?? unavailable}
        detail={topKill ? `${count.format(topKill[1])} killed` : combatNote} />
      <Metric label="Most killed by" value={topDeath?.[0] ?? unavailable}
        detail={topDeath ? `${count.format(topDeath[1])} deaths` : player ? 'No attributed deaths recorded' : combatNote} />
      {player && <Metric label="Credited kills" value={count.format(total(player.kills))}
        detail="Enemy kills attributed to this player" />}
      {player && <Metric label="Player deaths" value={count.format(total(player.deaths))}
        detail="Deaths attributed to this player" />}
      <Metric label={crew ? 'Observed value lost' : 'Last-grabber value lost'}
        value={loss ? money.format(loss.value) : unavailable}
        detail={`${count.format(loss?.events ?? 0)} recorded loss events`} />
    </dl>
    {crew && <Table title="Player comparison" columns={['Player', 'Rounds', 'Kills', 'Deaths', 'K/D', 'Damage dealt', 'Value lost']}
      rows={[...new Set([...crew.members, ...Object.keys(crew.playerKills), ...Object.keys(crew.playerValueLost)])].map(id => [
        players.get(id)?.name ?? id, count.format(crew.participation[id] ?? 0),
        crew.playerKills[id] ? count.format(crew.playerKills[id]) : unavailable, unavailable, unavailable, unavailable,
        money.format(crew.playerValueLost[id] ?? 0)
      ])}
      footer={uncreditedKills || crew.unattributedLoss.events ? [
        'Unattributed', unavailable, uncreditedKills ? count.format(uncreditedKills) : unavailable,
        unavailable, unavailable, unavailable,
        crew.unattributedLoss.events ? money.format(crew.unattributedLoss.value) : unavailable
      ] : undefined} />}
    <div className="rankings">
      <Table title="Enemies killed" columns={['Enemy', 'Kills']} rows={rankingRows(killRanking)}
        empty={crew && hasCombat ? 'No enemy deaths recorded for this crew.'
          : crew ? 'This database has no combat history.' : 'No enemy kills attributed to this player.'} />
      <Table title="Deaths by cause" columns={['Cause', 'Deaths']} rows={rankingRows(deathRanking)}
        empty={crew && hasCombat ? 'No player deaths recorded for this crew.'
          : crew ? 'This database has no combat history.' : 'No deaths with a recorded victim for this player.'} />
      <WeaponsTable weapons={player?.weapons ?? crew?.weapons ?? []} />
      <Table title={crew ? 'Valuables broken' : 'Attributed valuable losses'} columns={['Scope', 'Loss events', 'Value lost']}
        footer={loss && [crew ? 'Crew total' : 'Career total', count.format(loss.events), money.format(loss.value)]}
        empty={crew ? 'Item names and confirmed break counts are unavailable.'
          : 'Includes losses across all runs where this player was recorded as last grabber.'} />
    </div>
  </article>;
}

type PlayerStats = { rounds: number; value: number; events: number; kills: Ranking; deaths: Ranking; weapons: WeaponStats[] };
type ScopeStats = {
  value: number; events: number; cleared: number;
  unattributedLoss: ValueLoss;
  players: Record<string, PlayerStats>; kills: Ranking; deaths: Ranking;
  weapons: WeaponStats[];
};
type Round = { id: string; number: number; level: string; outcome: string | null; stats: ScopeStats };
type Run = {
  id: string; startedAt: string; lastPlayed: string; currentLevel: string | null;
  outcome: string | null; stats: ScopeStats; rounds: Round[];
};

const dateTime = new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'short' });
const formatDate = (value: string) => {
  const date = new Date(value);
  return Number.isNaN(date.getTime()) ? value : dateTime.format(date);
};
const outcome = (value: string | null) => value?.replaceAll('_', ' ') ?? 'Open';
const total = (ranking: Ranking) => ranking.reduce((sum, [, n]) => sum + n, 0);
const route = (...parts: string[]) => '#/' + parts.map(encodeURIComponent).join('/');
const readRoute = () => window.location.hash.slice(2).split('/').map(part => {
  try { return decodeURIComponent(part); } catch { return part; }
});
const roundName = (round: Round) => `Round ${round.number} · ${round.level}`;

function Overview({ scope, title, children }: { scope?: string; title: string; children?: ReactNode }) {
  return <header className="profile-header">
    <div>
      {scope && <p className="scope">{scope}</p>}
      <h1>{title}</h1>
      {children && <p className="activity">{children}</p>}
    </div>
  </header>;
}

function ScopedStats({ run, round, runTitle, players, playerId, hasCombat }: {
  run: Run; round?: Round; runTitle: string; players: Map<string, Player>;
  playerId?: string; hasCombat: boolean;
}) {
  const stats = round?.stats ?? run.stats;
  const base = round ? ['runs', run.id, 'round', round.id] : ['runs', run.id];
  const player = playerId ? stats.players[playerId] : undefined;
  const uncreditedKills = total(stats.kills) - Object.values(stats.players)
    .reduce((sum, entry) => sum + total(entry.kills), 0);
  const name = (id: string) => players.get(id)?.name ?? id;
  const title = round ? roundName(round) : runTitle;
  const combatCount = (ranking: Ranking) => hasCombat ? count.format(total(ranking)) : unavailable;

  return <article>
    <nav className="breadcrumbs" aria-label="Breadcrumb">
      <a href={route('runs')}>Runs</a>
      {(round || player) && <a href={route('runs', run.id)}>{runTitle}</a>}
      {round && player && <a href={route(...base)}>{roundName(round)}</a>}
    </nav>
    <Overview scope={player ? 'Player stats' : round ? 'Round crew stats' : 'Run crew stats'} title={player && playerId ? name(playerId) : title}>
      {player ? title : round ? outcome(round.outcome) : <>Started {formatDate(run.startedAt)} · Last played {formatDate(run.lastPlayed)} · {outcome(run.outcome)}</>}
    </Overview>
    {player ? <>
      <dl className="metrics">
        <Metric label="Rounds played" value={count.format(player.rounds)} detail={round ? outcome(round.outcome) : 'Recorded participation'} />
        <Metric label="Last-grabber value lost" value={money.format(player.value)}
          detail={`${count.format(player.events)} loss events with this player recorded as last grabber`} />
        <Metric label="Credited kills" value={count.format(total(player.kills))} detail="Enemy kills attributed to this player" />
        <Metric label="Player deaths" value={count.format(total(player.deaths))} detail="Deaths attributed to this player" />
      </dl>
      <Table title="Enemies killed" columns={['Enemy', 'Kills']} rows={player.kills}
        empty="No enemy kills attributed to this player." />
      <Table title="Deaths by cause" columns={['Cause', 'Deaths']} rows={player.deaths}
        empty="No deaths with a recorded victim for this player." />
      <WeaponsTable weapons={player.weapons} />
    </> : <>
      <dl className="metrics">
        <Metric label={round ? 'Round outcome' : 'Rounds cleared'} value={round ? outcome(round.outcome) : `${count.format(stats.cleared)} / ${count.format(run.rounds.length)}`}
          detail={round ? round.level : run.currentLevel ? `Latest level: ${run.currentLevel}` : 'No recorded level'} />
        <Metric label="Enemy kills" value={combatCount(stats.kills)} detail={hasCombat ? `${count.format(uncreditedKills)} unattributed` : 'Combat history unavailable'} />
        <Metric label="Player deaths" value={combatCount(stats.deaths)} detail={hasCombat ? 'Recorded crew deaths' : 'Combat history unavailable'} />
        <Metric label="Observed value lost" value={money.format(stats.value)} detail={`${count.format(stats.events)} recorded loss events`} />
      </dl>
      <Table title="Players" columns={['Player', 'Rounds played', 'Credited kills', 'Deaths', 'Last-grabber value lost']}
        rows={Object.entries(stats.players).map(([id, entry]) => [
          <a href={route(...base, 'player', id)}>{name(id)}</a>, count.format(entry.rounds), count.format(total(entry.kills)),
          count.format(total(entry.deaths)), money.format(entry.value)
        ])} footer={uncreditedKills || stats.unattributedLoss.events ? [
          'Unattributed', unavailable, uncreditedKills ? count.format(uncreditedKills) : unavailable, unavailable,
          stats.unattributedLoss.events ? money.format(stats.unattributedLoss.value) : unavailable
        ] : undefined} empty="No player participation recorded." />
      <div className="rankings">
        <Table title="Enemies killed" columns={['Enemy', 'Kills']} rows={stats.kills}
          empty={hasCombat ? 'No enemy deaths recorded.' : 'Combat history unavailable.'} />
        <Table title="Deaths by cause" columns={['Cause', 'Deaths']} rows={stats.deaths}
          empty={hasCombat ? 'No player deaths recorded.' : 'Combat history unavailable.'} />
        <WeaponsTable weapons={stats.weapons} />
      </div>
      {!round && <div className="rounds">
        <Table title="Rounds" columns={['Round', 'Outcome', 'Enemy kills', 'Player deaths', 'Value lost']}
          rows={run.rounds.map(entry => [
            <a href={route('runs', run.id, 'round', entry.id)}>{roundName(entry)}</a>,
            outcome(entry.outcome), combatCount(entry.stats.kills), combatCount(entry.stats.deaths), money.format(entry.stats.value)
          ])} footer={run.rounds.length ? ['Run total', `${stats.cleared} cleared`, combatCount(stats.kills),
            combatCount(stats.deaths), money.format(stats.value)] : undefined}
          empty={run.rounds.length ? undefined : 'No rounds recorded.'} />
      </div>}
    </>}
  </article>;
}

function App() {
  const [[tab, id, scope, scopeId, roundScope, roundPlayerId], setLocation] = useState(readRoute);
  const [profiles, setProfiles] = useState<Profiles>();
  const [error, setError] = useState('');
  const [loading, setLoading] = useState(true);

  async function refresh() {
    setLoading(true);
    setError('');
    try {
      const response = await fetch('/api/profiles');
      const data = await response.json();
      if (!response.ok) throw new Error(data.error);
      setProfiles(data);
    } catch (error) {
      setError(error instanceof Error ? error.message : 'Could not load stats.');
    } finally {
      setLoading(false);
    }
  }

  useEffect(() => { void refresh(); }, []);
  useEffect(() => {
    const followRoute = () => {
      setLocation(readRoute());
      window.scrollTo(0, 0);
    };
    window.addEventListener('hashchange', followRoute);
    return () => window.removeEventListener('hashchange', followRoute);
  }, []);

  const career = tab === 'career';
  const players = new Map(profiles?.players.map(player => [player.id, player]));
  const crews = profiles?.crews ?? [];
  const crewName = (members: string[]) => members.map(member => players.get(member)?.name ?? member).join(', ');
  const selectedPlayer = id === 'player' ? players.get(scope) : undefined;
  const selectedCrew = id === 'crew' ? crews.find(crew => crew.id === scope) : undefined;
  const run = profiles?.runs.find(run => run.id === id);
  const round = scope === 'round' ? run?.rounds.find(round => round.id === scopeId) : undefined;
  const playerId = scope === 'round' && roundScope === 'player' ? roundPlayerId : scope === 'player' ? scopeId : undefined;
  const runName = (entry: Run) => crewName(Object.keys(entry.stats.players)) || 'Run';
  const validRun = run && (scope !== 'round' || round) && (!playerId || Object.hasOwn((round?.stats ?? run.stats).players, playerId));

  return <>
    <header className="masthead">
      <div className="masthead-inner">
        <span className="wordmark">R.E.P.O. <strong>STATS</strong></span>
        <nav aria-label="Main">
          <a href={route('runs')} aria-current={!career ? 'page' : undefined}>Runs</a>
          <a href={route('career')} aria-current={career ? 'page' : undefined}>Career</a>
        </nav>
        <button type="button" className="refresh" onClick={refresh} disabled={loading}>{loading ? 'Refreshing…' : 'Refresh'}</button>
      </div>
    </header>
    <main aria-busy={loading}>
      {error && <p className="status error" role="alert">{error}</p>}
      {!profiles && loading && <p className="status" role="status">Reading tracer database…</p>}
      {profiles && (career ? selectedPlayer || selectedCrew ? <>
        <nav className="breadcrumbs" aria-label="Breadcrumb"><a href={route('career')}>Career</a></nav>
        <Profile title={selectedPlayer?.name ?? crewName(selectedCrew?.members ?? [])}
          player={selectedPlayer} crew={selectedCrew} players={players} hasCombat={profiles.hasCombat} />
      </> : <>
        <Overview title="Career" />
        {id && <p className="status">The requested profile could not be found.</p>}
        <div className="rankings">
          <Table title="Players" columns={['Player', 'Runs', 'Rounds']} rows={profiles.players.map(player => [
            <a href={route('career', 'player', player.id)}>{player.name}</a>, count.format(player.runs), count.format(player.rounds)
          ])} empty="No players recorded yet." />
          <Table title="Crews" columns={['Crew', 'Runs', 'Rounds']} rows={crews.map(crew => [
            <a href={route('career', 'crew', crew.id)}>{crewName(crew.members)}</a>, count.format(crew.runs), count.format(crew.rounds)
          ])} empty="No crews with a recorded lineup yet." />
        </div>
      </> : validRun ? <ScopedStats run={run} round={round} runTitle={runName(run)} players={players}
        playerId={playerId} hasCombat={profiles.hasCombat} /> : <>
        <Overview title="Runs" />
        {id && <p className="status">The requested stats could not be found.</p>}
        <div className="rounds">
          <Table title="Recent runs" columns={['Crew', 'Started', 'Last played', 'Current level']}
            rows={profiles.runs.map(entry => [
              <a href={route('runs', entry.id)}>{runName(entry)}</a>,
              formatDate(entry.startedAt), formatDate(entry.lastPlayed), entry.currentLevel ?? unavailable
            ])} empty="No runs recorded yet." />
        </div>
      </>)}
    </main>
  </>;
}

createRoot(document.getElementById('root')!).render(<App />);
