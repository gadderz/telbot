import React, { useState } from 'react';
import { BellRing, Monitor, Send } from 'lucide-react';
import { Field, Message, PageHeading, request } from './ui.jsx';

export default function Delivery({ settings, state, refresh }) {
  const [url, setUrl] = useState('');
  const [notice, setNotice] = useState(null);
  const [pending, setPending] = useState(false);
  async function save(value) {
    setNotice(null);
    setPending(true);
    try {
      await request('/discord', 'PUT', { url: value });
      setUrl('');
      await refresh();
      setNotice({ text: value ? 'Discord webhook saved.' : 'Discord delivery disabled.', success: true });
    } catch (error) { setNotice({ text: error.message }); }
    finally { setPending(false); }
  }

  return <>
    <PageHeading title="Delivery" description="Manage the destinations available to your filters." />
    <Message {...notice} />
    <div className="integration-grid">
      <section className="panel integration">
        <div className="panel-header"><span className="stat-icon blue"><Monitor size={21} /></span><div><h2>Windows notifications</h2><p>{state.windowsAvailable ? 'Available on this PC' : 'Available in the Windows build'}</p></div></div>
        <div className="card-body"><p>Show a desktop notification for filters routed to Windows.</p><div className="actions">
          <button className="button secondary" disabled={!state.windowsAvailable} onClick={async () => {
            try { await request('/desktop/test', 'POST'); setNotice({ text: 'Test notification sent to Windows.', success: true }); }
            catch (error) { setNotice({ text: error.message }); }
          }}><BellRing size={17} />Test desktop alert</button>
        </div></div>
      </section>
      <section className="panel integration">
        <div className="panel-header"><span className="stat-icon violet"><Send size={21} /></span><div><h2>Discord webhook</h2><p>{state.discordStatus}</p></div></div>
        <form className="card-body" onSubmit={event => { event.preventDefault(); save(url.trim()); }}>
          <Field label="Webhook URL" help="Copy the URL from Discord → Server Settings → Integrations."><input type="password" autoComplete="off" required value={url} onChange={event => setUrl(event.target.value)}
            placeholder={settings.discordConfigured ? 'Enter a new URL to replace the saved webhook' : 'https://discord.com/api/webhooks/…'} /></Field>
          <div className="actions"><button className="button primary" disabled={pending || !url.trim()}>Save webhook</button>
            {settings.discordConfigured && <button type="button" className="button secondary" disabled={pending} onClick={() => { if (window.confirm('Disable Discord delivery?')) save(''); }}>Disable Discord</button>}</div>
        </form>
      </section>
    </div>
  </>;
}
