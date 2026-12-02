import React, { useEffect, useRef, useState } from 'react';
import { Filter, Monitor, Pencil, Plus, Search, Send, Trash2, X } from 'lucide-react';
import { Destinations, Empty, Field, Message, PageHeading, Select, Toggle, parseLines, request } from './ui.jsx';

const modes = { Keyword: 'Any term', Prefix: 'Starts with', All: 'All terms' };
const emptyRule = () => ({ id: crypto.randomUUID(), name: '', mode: 'Keyword', terms: [], exclude: [], destinations: 1, enabled: true, discordWebhookIds: [] });

export default function Filters({ settings, refresh }) {
  const { rules, globalExclusions } = settings.filters;
  const { discordWebhooks } = settings;
  const webhookNames = new Map(discordWebhooks.map(hook => [hook.id, hook.name]));
  const [query, setQuery] = useState('');
  const [selected, setSelected] = useState(null);
  const [pending, setPending] = useState(false);
  const [notice, setNotice] = useState(null);
  const [exclusions, setExclusions] = useState(globalExclusions.join('\n'));
  const [editingExclusions, setEditingExclusions] = useState(false);
  const enabled = rules.filter(rule => rule.enabled);
  const visible = rules.filter(rule => `${rule.name} ${rule.terms.join(' ')}`.toLowerCase().includes(query.trim().toLowerCase()));

  async function save(next, global = globalExclusions, text = 'Filter updated.') {
    setPending(true);
    setNotice(null);
    try {
      await request('/rules', 'PUT', { rules: next, globalExclusions: global });
      await refresh();
      setNotice({ text, success: true });
      return true;
    } catch (error) {
      setNotice({ text: error.message, success: false });
      return false;
    } finally { setPending(false); }
  }

  async function saveRule(rule) {
    const exists = rules.some(item => item.id === rule.id);
    const next = exists ? rules.map(item => item.id === rule.id ? rule : item) : [...rules, rule];
    if (await save(next, globalExclusions, exists ? 'Filter updated.' : 'Filter added.')) setSelected(null);
  }

  return <>
    <PageHeading title="Filters" description="Match messages and choose where each rule sends its alerts."
      action={<button className="button primary" onClick={() => { setNotice(null); setSelected(emptyRule()); }}><Plus size={19} />Add filter</button>} />
    <div className="stats">
      <Stat Icon={Filter} title="Active filters" value={enabled.length} detail={`${rules.length} total rules`} tone="mint" />
      <Stat Icon={Monitor} title="Windows routes" value={enabled.filter(rule => rule.destinations & 1).length} detail="Active filters" tone="blue" />
      <Stat Icon={Send} title="Discord routes" value={enabled.filter(rule => rule.destinations & 2).length} detail="Active filters" tone="violet" />
    </div>
    {!selected && <Message {...notice} />}
    <section className="panel filters-panel">
      <div className="panel-header"><div><h2>Filter rules <span className="count">{rules.length}</span></h2><p>Pick destinations individually for each rule.</p></div>
        <label className="search"><Search size={18} /><input aria-label="Search filters" value={query} onChange={event => setQuery(event.target.value)} placeholder="Search filters" /></label>
      </div>
      {visible.length === 0 ? <Empty title={query ? 'No matching filters' : 'Create your first filter'}
        description={query ? 'Try another rule name or term.' : 'Add a keyword, prefix, or group of terms to start matching offers.'}
        action={!query && <button className="button secondary" onClick={() => { setNotice(null); setSelected(emptyRule()); }}><Plus size={17} />Add a rule</button>} /> :
        <div className="table-scroll"><table><thead><tr><th>Filter</th><th>Match</th><th>Destinations</th><th>Enabled</th><th><span className="sr-only">Actions</span></th></tr></thead>
          <tbody>{visible.map(rule => <tr key={rule.id} className={!rule.enabled ? 'row-muted' : ''}>
            <td><button className="cell-link" onClick={() => { setNotice(null); setSelected(rule); }}>{rule.name}</button><span className="rule-terms" title={rule.terms.join(' · ')}>{rule.terms.join(' · ')}</span></td>
            <td><span className="mode">{modes[rule.mode]}</span></td><td><Destinations value={rule.destinations}
              discordNames={rule.discordWebhookIds.map(id => webhookNames.get(id)).filter(Boolean)} muted={!rule.enabled} /></td>
            <td><Toggle label={`Enable ${rule.name}`} checked={rule.enabled} disabled={pending} onChange={value => save(rules.map(item => item.id === rule.id ? { ...item, enabled: value } : item))} /></td>
            <td><div className="row-actions"><button type="button" className="icon-button" title={`Edit ${rule.name}`} aria-label={`Edit ${rule.name}`} onClick={() => { setNotice(null); setSelected(rule); }}><Pencil size={16} /></button>
              <button type="button" className="icon-button danger" title={`Delete ${rule.name}`} aria-label={`Delete ${rule.name}`} disabled={pending} onClick={() => {
                if (window.confirm(`Delete the filter “${rule.name}”?`)) save(rules.filter(item => item.id !== rule.id), globalExclusions, 'Filter deleted.');
              }}><Trash2 size={16} /></button></div></td>
          </tr>)}</tbody></table></div>}
    </section>
    <section className="panel exclusions-panel">
      <div className="panel-header"><div><h2>Global exclusions</h2><p>Block a message for every filter when it contains one of these terms.</p></div>
        {!editingExclusions && <button className="button secondary" onClick={() => { setExclusions(globalExclusions.join('\n')); setEditingExclusions(true); }}>Edit exclusions</button>}
      </div>
      {editingExclusions ? <form className="card-body" onSubmit={async event => { event.preventDefault(); if (await save(rules, parseLines(exclusions), 'Global exclusions saved.')) setEditingExclusions(false); }}>
        <Field label="Excluded words or phrases" help="Enter one term per line."><textarea value={exclusions} onChange={event => setExclusions(event.target.value)} rows={3} /></Field>
        <div className="actions"><button type="button" className="button secondary" onClick={() => setEditingExclusions(false)}>Cancel</button><button className="button primary" disabled={pending}>Save exclusions</button></div>
      </form> : <div className="exclusion-list">{globalExclusions.length ? globalExclusions.map((term, index) => <span className="chip" key={`${term}${index}`}>{term}</span>) : <span className="muted">No global exclusions</span>}</div>}
    </section>
    {selected && <RuleEditor key={selected.id} rule={selected} discordWebhooks={discordWebhooks} isNew={!rules.some(rule => rule.id === selected.id)}
      onClose={() => { if (!pending) { setSelected(null); setNotice(null); } }} onSave={saveRule} pending={pending} notice={notice} />}
  </>;
}

function Stat({ Icon, title, value, detail, tone }) {
  return <div className="stat"><span className={`stat-icon ${tone}`}><Icon size={19} /></span><div><span className="stat-label">{title}</span><div className="stat-value">{value}<small>{detail}</small></div></div></div>;
}

function RuleEditor({ rule, discordWebhooks, isNew, onClose, onSave, pending, notice }) {
  const [draft, setDraft] = useState(rule);
  const [terms, setTerms] = useState(rule.terms.join('\n'));
  const [exclude, setExclude] = useState(rule.exclude.join('\n'));
  const [error, setError] = useState('');
  const dialog = useRef();
  useEffect(() => {
    const element = dialog.current;
    element.showModal();
    return () => { if (element.open) element.close(); };
  }, []);
  const update = (key, value) => setDraft(before => ({ ...before, [key]: value }));
  function toggleDiscord(id, checked) {
    setDraft(before => {
      const discordWebhookIds = checked ? [...before.discordWebhookIds, id] : before.discordWebhookIds.filter(item => item !== id);
      const destinations = (before.destinations & 1) | (discordWebhookIds.length ? 2 : 0);
      return { ...before, destinations, discordWebhookIds };
    });
  }
  const submit = event => {
    event.preventDefault();
    const parsed = parseLines(terms);
    if (!draft.name.trim() || !parsed.length) { setError('Enter a name and at least one match term.'); return; }
    if (draft.enabled && !draft.destinations) { setError('Select at least one destination for an enabled filter.'); return; }
    setError('');
    onSave({ ...draft, name: draft.name.trim(), terms: parsed, exclude: parseLines(exclude) });
  };
  return <dialog className="rule-dialog" ref={dialog} aria-labelledby="rule-title" onCancel={event => { event.preventDefault(); onClose(); }}>
    <form onSubmit={submit} className="editor">
      <header className="editor-header"><div><h2 id="rule-title">{isNew ? 'Add filter' : 'Edit filter'}</h2><p>Set match terms and delivery destinations.</p></div>
        <button type="button" className="icon-button" aria-label="Close editor" onClick={onClose}><X size={21} /></button></header>
      <div className="editor-fields">
        <Message text={error || (!notice?.success ? notice?.text : '')} />
        <Field label="Filter name"><input autoFocus value={draft.name} onChange={event => update('name', event.target.value)} placeholder="e.g. Soundbar" required maxLength={120} /></Field>
        <Field label="Match type"><Select value={draft.mode} onChange={event => update('mode', event.target.value)}>
          {Object.entries(modes).map(([key, label]) => <option key={key} value={key}>{label}</option>)}
        </Select></Field>
        <Field label="Match terms" help={draft.mode === 'All' ? 'Enter one term per line. Every term must appear, in any order.' : 'Enter one word or phrase per line.'}>
          <textarea rows={3} value={terms} onChange={event => setTerms(event.target.value)} placeholder="soundbar" required />
        </Field>
        <Field label="Exclude from this filter" help="Optional. Enter one word or phrase per line."><textarea rows={2} value={exclude} onChange={event => setExclude(event.target.value)} placeholder="refurbished" /></Field>
        <fieldset className="choice-field"><legend>Destinations</legend><div className="choices">
          <label className={`choice ${(draft.destinations & 1) ? 'chosen' : ''}`}>
            <Monitor size={18} /><span>Windows</span><input type="checkbox" checked={(draft.destinations & 1) !== 0}
              onChange={event => update('destinations', event.target.checked ? draft.destinations | 1 : draft.destinations & ~1)} />
          </label>
          {discordWebhooks.map(hook => <label className={`choice ${draft.discordWebhookIds.includes(hook.id) ? 'chosen' : ''}`} key={hook.id}>
            <Send size={18} /><span>{hook.name}{!hook.hasUrl && <small>Webhook URL required</small>}</span>
            <input type="checkbox" checked={draft.discordWebhookIds.includes(hook.id)} onChange={event => toggleDiscord(hook.id, event.target.checked)} />
          </label>)}
        </div>{discordWebhooks.length === 0 && <a className="text-link discord-setup-link" href="#delivery">Set up Discord destinations</a>}</fieldset>
        <div className="enable-field"><span>Filter enabled</span><Toggle label="Filter enabled" checked={draft.enabled} onChange={value => update('enabled', value)} /></div>
      </div>
      <footer className="editor-footer"><button type="button" className="button secondary" onClick={onClose} disabled={pending}>Cancel</button><button className="button primary" disabled={pending}>{pending ? 'Saving…' : 'Save filter'}</button></footer>
    </form>
  </dialog>;
}
