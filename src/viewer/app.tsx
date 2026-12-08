import { useEffect, useState } from 'react';
import { createRoot } from 'react-dom/client';
import type { CSSProperties, ReactNode } from 'react';
import './app.css';

type Ranking = [name: string, count: number][];
type Player = {
  id: string; name: string; color: string | null; runs: number; rounds: number;
  soloLoss: { runs: number; events: number; value: number };
};
type Crew = {
  id: string; members: string[]; runs: number; rounds: number; cleared: number;
  value: number; events: number; participation: Record<string, number>; kills: Ranking; deaths: Ranking;
};
type Profiles = { players: Player[]; crews: Crew[]; hasCombat: boolean };
type View = 'player' | 'crew';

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

function Profile({ title, player, crew, players, hasCombat }: {
  title: string; player?: Player; crew?: Crew; players: Map<string, Player>; hasCombat: boolean;
}) {
  const kills = crew?.kills.reduce((sum, [, value]) => sum + value, 0) ?? 0;
  const deaths = crew?.deaths.reduce((sum, [, value]) => sum + value, 0) ?? 0;
  const topKill = crew?.kills[0];
  const topDeath = crew?.deaths[0];
  const combatNote = crew
    ? hasCombat ? 'No events recorded' : 'Combat history unavailable'
    : 'Individual attribution unavailable';
  const rankingRows = (ranking?: Ranking) => ranking?.map(([name, value]) => [name, count.format(value)]);
  const color = player?.color && /^#[0-9a-f]{6}$/i.test(player.color) ? player.color : undefined;
  const runs = player?.runs ?? crew?.runs ?? 0;
  const rounds = player?.rounds ?? crew?.rounds ?? 0;
  const soloLoss = player?.soloLoss.runs ? player.soloLoss : undefined;
  const loss = crew ?? soloLoss;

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
      <Metric label="Kill/death ratio" value={crew && deaths ? (kills / deaths).toFixed(2) : unavailable}
        detail={crew && hasCombat ? `${count.format(kills)} kills / ${count.format(deaths)} deaths` : combatNote} />
      <Metric label="Most killed enemy" value={topKill?.[0] ?? unavailable}
        detail={topKill ? `${count.format(topKill[1])} killed` : combatNote} />
      <Metric label="Most killed by" value={topDeath?.[0] ?? unavailable}
        detail={topDeath ? `${count.format(topDeath[1])} deaths` : combatNote} />
      <Metric label={crew ? 'Observed value lost' : 'Solo value lost'}
        value={loss ? money.format(loss.value) : unavailable}
        detail={loss ? `${count.format(loss.events)} recorded loss events` : 'No solo runs recorded'} />
    </dl>
    {crew && <Table title="Player comparison" columns={['Player', 'Rounds', 'Kills', 'Deaths', 'K/D', 'Damage dealt', 'Value lost']}
      rows={crew.members.map(id => [players.get(id)?.name ?? id, count.format(crew.participation[id]),
        unavailable, unavailable, unavailable, unavailable, unavailable])} />}
    <div className="rankings">
      <Table title="Enemies killed" columns={['Enemy', 'Kills']} rows={rankingRows(crew?.kills)}
        empty={crew && hasCombat ? 'No enemy deaths recorded for this crew.'
          : crew ? 'This database has no combat history.' : 'Enemy kills are recorded for the crew.'} />
      <Table title="Deaths by cause" columns={['Cause', 'Deaths']} rows={rankingRows(crew?.deaths)}
        empty={crew && hasCombat ? 'No player deaths recorded for this crew.'
          : crew ? 'This database has no combat history.' : 'Death causes are recorded for the crew.'} />
      <Table title="Weapons used" columns={['Weapon', 'Uses', 'Damage dealt']} empty="Weapon usage and damage are unavailable in SQLite." />
      <Table title={crew ? 'Valuables broken' : 'Valuables broken in solo runs'} columns={['Scope', 'Loss events', 'Value lost']}
        footer={loss && [crew ? 'Crew total' : 'Solo runs', count.format(loss.events), money.format(loss.value)]}
        empty={crew ? 'Item names and confirmed break counts are unavailable.'
          : 'Solo totals include runs where this player was the only recorded crew member.'} />
    </div>
  </article>;
}

function App() {
  const [view, setView] = useState<View>('player');
  const [selection, setSelection] = useState({ player: '', crew: '' });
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
      setError(error instanceof Error ? error.message : 'Could not load profiles.');
    } finally {
      setLoading(false);
    }
  }

  useEffect(() => { void refresh(); }, []);
  const players = new Map(profiles?.players.map(player => [player.id, player]));
  const crews = profiles?.crews ?? [];
  const crewName = (crew: Crew) => crew.members.map(id => players.get(id)?.name ?? id).join(', ');
  const options = view === 'crew'
    ? crews.map(crew => ({ id: crew.id, name: crewName(crew) }))
    : profiles?.players ?? [];
  const selected = options.find(option => option.id === selection[view]) ?? options[0];

  return <>
    <header className="masthead">
      <div className="masthead-inner">
        <span className="wordmark">R.E.P.O. <strong>STATS</strong></span>
        <button type="button" className="refresh" onClick={refresh} disabled={loading}>{loading ? 'Refreshing…' : 'Refresh'}</button>
      </div>
    </header>
    <main aria-busy={loading}>
      <div className="controls">
        <nav aria-label="Profiles">
          <button type="button" aria-pressed={view === 'player'} onClick={() => setView('player')}>Player profile</button>
          <button type="button" aria-pressed={view === 'crew'} onClick={() => setView('crew')}>Crew profile</button>
        </nav>
        {selected && <label>{view === 'player' ? 'Player' : 'Crew'}
          <select value={selected.id} onChange={event => setSelection({ ...selection, [view]: event.target.value })}>
            {options.map(option => <option key={option.id} value={option.id}>{option.name}</option>)}
          </select>
        </label>}
      </div>
      {error && <p className="status error" role="alert">{error}</p>}
      {selected && profiles
        ? <Profile title={selected.name} player={view === 'player' ? players.get(selected.id) : undefined}
          crew={view === 'crew' ? crews.find(crew => crew.id === selected.id) : undefined}
          players={players} hasCombat={profiles.hasCombat} />
        : !error && <p className="status" role="status">{loading ? 'Reading tracer database…'
          : view === 'player' ? 'No players recorded yet.' : 'No crews with a recorded lineup yet.'}</p>}
    </main>
  </>;
}

createRoot(document.getElementById('root')!).render(<App />);
