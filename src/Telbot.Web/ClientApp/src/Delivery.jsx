import React, { useState } from 'react';
import { BellRing, Monitor, Pencil, Plus, Send, Trash2 } from 'lucide-react';
import { Field, Message, PageHeading, request } from './ui.jsx';

export default function Delivery({ settings, state, refresh }) {
  const [editor, setEditor] = useState(null);
  const [notice, setNotice] = useState(null);
  const [pending, setPending] = useState(false);
  const { discordWebhooks, filters } = settings;

  async function change(action, success) {
    setPending(true);
    setNotice(null);
    try {
      await action();
      await refresh();
      setEditor(null);
      setNotice({ text: success, success: true });
    } catch (error) { setNotice({ text: error.message }); }
    finally { setPending(false); }
  }

  function save(event) {
    event.preventDefault();
    const path = editor.id ? '/discord/' + editor.id : '/discord';
    change(() => request(path, editor.id ? 'PUT' : 'POST', { name: editor.name.trim(), url: editor.url.trim() || null }),
      'Discord destination saved.');
  }

  function remove(hook) {
    const prompt = 'Remove “' + hook.name + '”? Its routes will be removed from filters. Filters with no remaining destination will be turned off.';
    if (window.confirm(prompt)) {
      change(() => request('/discord/' + hook.id, 'DELETE'), 'Discord destination removed.');
    }
  }

  return <>
    <PageHeading title="Delivery" description="Configure the channels that can receive matching offers." />
    <Message {...notice} />
    <div className="integration-grid delivery-grid">
      <section className="panel integration">
        <div className="panel-header discord-header">
          <span className="stat-icon violet"><Send size={21} /></span>
          <div><h2>Discord destinations</h2><p>Give each channel a name to recognize it in Filters.</p></div>
          <button className="button primary" disabled={pending}
            onClick={() => setEditor({ name: '', url: '' })}><Plus size={16} />Add webhook</button>
        </div>
        {discordWebhooks.length === 0 && !editor && <div className="card-body"><p className="muted">Add a webhook to route offers to a Discord channel.</p></div>}
        {discordWebhooks.map(hook => {
          const assigned = filters.rules.filter(rule => rule.discordWebhookIds.includes(hook.id)).length;
          return <div className="webhook-row" key={hook.id}>
            <div className="webhook-label"><strong>{hook.name}</strong>
              <small>{state.discordStatuses?.[hook.id] ?? (hook.hasUrl ? 'Webhook configured' : 'Webhook URL required')}</small>
            </div>
            <span className="muted">{assigned} {assigned === 1 ? 'filter' : 'filters'}</span>
            <div className="row-actions">
              <button className="icon-button" aria-label={'Edit ' + hook.name} title="Edit destination" disabled={pending}
                onClick={() => setEditor({ ...hook, url: '' })}><Pencil size={16} /></button>
              <button className="icon-button danger" aria-label={'Remove ' + hook.name} title="Remove destination" disabled={pending}
                onClick={() => remove(hook)}><Trash2 size={16} /></button>
            </div>
          </div>;
        })}
        {editor && <form className="card-body webhook-editor" onSubmit={save}>
          <h3>{editor.id ? 'Edit webhook' : 'Add webhook'}</h3>
          <Field label="Destination name"><input required maxLength={60} placeholder="e.g. Hardware offers" value={editor.name}
            onChange={event => setEditor({ ...editor, name: event.target.value })} /></Field>
          <Field label="Webhook URL" help="Copy this URL from Discord → Server Settings → Integrations."><input type="password"
            autoComplete="off" required={!editor.hasUrl} value={editor.url} onChange={event => setEditor({ ...editor, url: event.target.value })}
            placeholder={editor.hasUrl ? 'Enter a new URL to replace the saved webhook' : 'https://discord.com/api/webhooks/…'} /></Field>
          <div className="actions">
            <button className="button primary" disabled={pending || !editor.name.trim() || (!editor.hasUrl && !editor.url.trim())}>Save webhook</button>
            <button type="button" className="button secondary" disabled={pending} onClick={() => setEditor(null)}>Cancel</button>
          </div>
        </form>}
      </section>
      <section className="panel integration">
        <div className="panel-header"><span className="stat-icon blue"><Monitor size={21} /></span><div><h2>Windows notifications</h2><p>{state.desktopRelayEnabled ? 'Available through the Windows receiver' : state.windowsAvailable ? 'Available on this PC' : 'Available in the Windows build or through the desktop relay'}</p></div></div>
        <div className="card-body"><p>Matching alerts show a product image when one is available.</p>
          <button className="button secondary" disabled={!state.windowsAvailable} onClick={async () => {
            try {
              await request('/desktop/test', 'POST');
              setNotice({ text: state.desktopRelayEnabled ? 'Test notification queued for the Windows receiver.' : 'Test notification sent to Windows.', success: true });
            }
            catch (error) { setNotice({ text: error.message }); }
          }}><BellRing size={17} />Test desktop alert</button>
        </div>
      </section>
    </div>
  </>;
}
