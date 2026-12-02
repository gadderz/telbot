import React, { useCallback, useEffect, useState } from 'react';
import { createRoot } from 'react-dom/client';
import { BellRing, Clock3, Filter, Pause, Play, Radio, Settings2, Zap } from 'lucide-react';
import Delivery from './Delivery.jsx';
import Filters from './Filters.jsx';
import History from './History.jsx';
import Setup from './Setup.jsx';
import Sources from './Sources.jsx';
import { Message, request } from './ui.jsx';
import './styles.css';

const navigation = [
  ['filters', 'Filters', Filter],
  ['sources', 'Telegram sources', Radio],
  ['delivery', 'Delivery', BellRing],
  ['history', 'Alert history', Clock3],
  ['setup', 'Setup', Settings2],
];
const activePage = () => {
  const hash = location.hash.slice(1);
  return navigation.some(([id]) => id === hash) ? hash : 'filters';
};

function App() {
  const [page, setPage] = useState(activePage);
  const [settings, setSettings] = useState(null);
  const [state, setState] = useState({ status: 'idle' });
  const [connectionError, setConnectionError] = useState('');
  const [actionError, setActionError] = useState('');
  const [pending, setPending] = useState(false);
  const refresh = useCallback(async () => setSettings(await request('/settings')), []);
  const poll = useCallback(async () => {
    try { setState(await request('/state')); setConnectionError(''); }
    catch (error) { setConnectionError(error.message); }
  }, []);

  useEffect(() => {
    const onHash = () => { setPage(activePage()); setActionError(''); };
    window.addEventListener('hashchange', onHash);
    refresh().catch(error => setConnectionError(error.message));
    poll();
    const timer = setInterval(poll, 2000);
    return () => { window.removeEventListener('hashchange', onHash); clearInterval(timer); };
  }, [refresh, poll]);

  function navigate(destination) { location.hash = destination; }
  async function toggleMonitor() {
    if (!state.monitoring && !settings?.telegramConfigured) { navigate('setup'); return; }
    setPending(true);
    setActionError('');
    try { await request(state.monitoring ? '/monitor/stop' : '/monitor/start', 'POST'); await poll(); }
    catch (error) { setActionError(error.message); }
    finally { setPending(false); }
  }

  const busy = ['connecting', 'reconnecting'].includes(state.status);
  const statusLabel = state.monitoring ? 'Monitoring' : state.login ? 'Sign-in required' : state.status === 'error' ? 'Connection error'
    : busy ? (state.status === 'reconnecting' ? 'Reconnecting' : 'Connecting') : 'Monitoring paused';
  const monitorLabel = state.monitoring ? 'Stop monitoring' : busy ? 'Connecting…' : 'Start monitoring';
  const requiresRestart = settings && !Array.isArray(settings.discordWebhooks) && ['filters', 'delivery'].includes(page);

  return <div className="shell">
    <aside className="sidebar">
      <a className="brand" href="#filters"><span><Zap size={22} strokeWidth={2.4} /></span><strong>Telbot</strong></a>
      <nav aria-label="Dashboard">
        {navigation.map(([id, label, Icon]) => <a href={`#${id}`} key={id} aria-current={page === id ? 'page' : undefined}>
          <Icon size={18} />{label}{id === 'history' && state.historyCount > 0 && <span className="nav-count">{state.historyCount}</span>}
          {id === 'setup' && state.login && <span className="nav-dot" />}
        </a>)}
      </nav>
      <div className="sidebar-footer"><span className={`status-dot ${state.connected ? 'live' : ''}`} />{state.connected ? 'Telegram connected' : 'Telegram disconnected'}</div>
    </aside>
    <div className="workspace">
      <header className="topbar">
        <span className="topbar-label">Control panel</span>
        <div className="actions"><span className={`status-pill ${state.monitoring ? 'live' : busy ? 'working' : ''}`}><i />{statusLabel}</span>
          <button className="button monitor-control" disabled={pending || busy || !settings} onClick={toggleMonitor}>
            {state.monitoring ? <Pause size={16} /> : <Play size={16} />}{monitorLabel}
          </button></div>
      </header>
      <main className="main">
        <Message text={connectionError || actionError || settings?.settingsError || state.deliveryError || (page !== 'setup' ? state.error : '')} />
        {state.login && page !== 'setup' && <div className="message info"><Radio size={18} />Telegram is waiting for a sign-in response.<button className="button secondary" onClick={() => navigate('setup')}>Open setup</button></div>}
        {!settings ? <p className="muted">Loading Telbot settings…</p> : requiresRestart
          ? <Message text="Restart Telbot to load the updated Filters and Delivery screens." /> : <>
          {page === 'filters' && <Filters settings={settings} refresh={refresh} />}
          {page === 'sources' && <Sources settings={settings} state={state} refresh={refresh} openSetup={() => navigate('setup')} />}
          {page === 'delivery' && <Delivery settings={settings} state={state} refresh={refresh} />}
          {page === 'history' && <History />}
          {page === 'setup' && <Setup settings={settings} state={state} refresh={refresh} poll={poll} />}
        </>}
      </main>
    </div>
  </div>;
}

createRoot(document.getElementById('root')).render(<App />);
