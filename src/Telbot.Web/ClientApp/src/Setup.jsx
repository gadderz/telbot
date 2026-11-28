import React, { useEffect, useState } from 'react';
import { KeyRound, Link2, Unplug } from 'lucide-react';
import { Field, Message, PageHeading, request } from './ui.jsx';

export default function Setup({ settings, state, refresh, poll }) {
  const [apiId, setApiId] = useState(settings.apiId ?? '');
  const [apiHash, setApiHash] = useState('');
  const [answer, setAnswer] = useState('');
  const [pending, setPending] = useState(false);
  const [notice, setNotice] = useState(null);
  const busy = state.connected || ['connecting', 'reconnecting'].includes(state.status);

  useEffect(() => { setAnswer(''); }, [state.login?.id]);

  async function act(callback, success) {
    setPending(true);
    setNotice(null);
    try {
      await callback();
      await refresh();
      await poll();
      if (success) setNotice({ text: success, success: true });
    } catch (error) { setNotice({ text: error.message }); }
    finally { setPending(false); }
  }

  return <>
    <PageHeading title="Telegram setup" description="Save your application credentials and connect your Telegram account." />
    <Message {...notice} />
    <Message text={state.error} />
    <section className="panel form-panel">
      <div className="panel-header"><span className="stat-icon mint"><KeyRound size={20} /></span><div><h2>API credentials</h2><p>{settings.telegramConfigured ? 'Credentials saved locally' : 'Credentials required to connect'}</p></div></div>
      <form className="card-body" onSubmit={event => {
        event.preventDefault();
        act(async () => { await request('/telegram/credentials', 'PUT', { apiId: Number(apiId), apiHash: apiHash.trim() }); setApiHash(''); }, 'Telegram credentials saved.');
      }}>
        <div className="form-columns"><Field label="API ID"><input type="number" min="1" max="2147483647" required disabled={busy} value={apiId} onChange={event => setApiId(event.target.value)} placeholder="12345678" /></Field>
          <Field label="API hash"><input type="password" autoComplete="off" required disabled={busy} value={apiHash} onChange={event => setApiHash(event.target.value)} placeholder={settings.telegramConfigured ? 'Enter a new hash to replace it' : '32-character API hash'} /></Field></div>
        <div className="actions"><button className="button primary" disabled={pending || busy}>Save credentials</button><a className="text-link" href="https://my.telegram.org/apps" target="_blank" rel="noreferrer">Get API credentials</a></div>
      </form>
    </section>
    <section className="panel form-panel">
      <div className="panel-header"><span className="stat-icon blue"><Link2 size={21} /></span><div><h2>Telegram session</h2><p>{state.connected ? 'Connected to your account' : state.login ? 'Sign-in required' : busy ? 'Connecting to Telegram…' : 'Disconnected'}</p></div></div>
      <div className="card-body">
        {state.login && <form className="login-form" onSubmit={event => {
          event.preventDefault();
          act(async () => { await request('/telegram/login', 'POST', { id: state.login.id, value: answer }); setAnswer(''); });
        }}><Field label={state.login.title} help={state.login.instructions}>
          <input type={state.login.maskInput ? 'password' : 'text'} autoComplete="off" required value={answer} onChange={event => setAnswer(event.target.value)} />
        </Field><button className="button primary" disabled={pending}>Continue</button></form>}
        {!busy ? <button className="button primary" disabled={pending || !settings.telegramConfigured} onClick={() => act(() => request('/telegram/connect', 'POST'))}><Link2 size={17} />Connect Telegram</button> :
          <button className="button secondary" disabled={pending} onClick={() => act(() => request('/telegram/disconnect', 'POST'), 'Telegram disconnected.')}><Unplug size={17} />Disconnect</button>}
      </div>
    </section>
  </>;
}
