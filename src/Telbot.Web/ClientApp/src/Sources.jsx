import React, { useEffect, useState } from 'react';
import { ChevronDown, Hash, ListFilter, Radio, RefreshCw, Search } from 'lucide-react';
import { Empty, Message, PageHeading, request } from './ui.jsx';

export default function Sources({ settings, state, refresh, openSetup }) {
  const [catalog, setCatalog] = useState([]);
  const [selected, setSelected] = useState(() => Object.fromEntries(settings.chats.map(chat => [chat.id, chat])));
  const [query, setQuery] = useState('');
  const [expanded, setExpanded] = useState(null);
  const [topics, setTopics] = useState({});
  const [restricted, setRestricted] = useState(() => Object.fromEntries(settings.chats.filter(chat => chat.topics.length).map(chat => [chat.id, true])));
  const [pending, setPending] = useState(false);
  const [loadingTopics, setLoadingTopics] = useState(null);
  const [notice, setNotice] = useState(null);
  const choices = new Map(catalog.map(chat => [chat.id, chat]));
  for (const chat of Object.values(selected)) if (!choices.has(chat.id)) choices.set(chat.id, { ...chat, isForum: chat.topics.length > 0, unavailable: true });
  const visible = Array.from(choices.values()).filter(chat => `${chat.name} ${chat.username || ''}`.toLowerCase().includes(query.trim().toLowerCase()));
  const count = Object.keys(selected).length;

  useEffect(() => {
    if (!state.connected) { setCatalog([]); return; }
    let active = true;
    request('/telegram/chats').then(result => { if (active) setCatalog(result); })
      .catch(error => { if (active) setNotice({ text: error.message }); });
    return () => { active = false; };
  }, [state.connected]);

  async function loadTopics(chat) {
    setExpanded(expanded === chat.id ? null : chat.id);
    if (expanded === chat.id || topics[chat.id] || !state.connected) return;
    setLoadingTopics(chat.id);
    try {
      const result = await request(`/telegram/topics/${chat.id}`);
      setTopics(before => ({ ...before, [chat.id]: result }));
    } catch (error) { setNotice({ text: error.message }); }
    finally { setLoadingTopics(null); }
  }

  function select(chat, checked) {
    setSelected(before => {
      if (checked) return { ...before, [chat.id]: { id: chat.id, name: chat.name, topics: [] } };
      const next = { ...before };
      delete next[chat.id];
      return next;
    });
    if (!checked) {
      setRestricted(before => ({ ...before, [chat.id]: false }));
      if (expanded === chat.id) setExpanded(null);
    }
  }

  function selectTopics(chatId, values) {
    setSelected(before => ({ ...before, [chatId]: { ...before[chatId], topics: values } }));
  }

  async function save() {
    if (Object.values(selected).some(chat => restricted[chat.id] && chat.topics.length === 0)) {
      setNotice({ text: 'Select at least one topic for each restricted group, or choose All topics.' });
      return;
    }
    setPending(true);
    setNotice(null);
    try {
      await request('/chats', 'PUT', Object.values(selected).map(chat => ({ ...chat, name: choices.get(chat.id).name })));
      await refresh();
      setNotice({ text: 'Telegram sources saved.', success: true });
    } catch (error) { setNotice({ text: error.message }); }
    finally { setPending(false); }
  }

  async function reloadCatalog() {
    setPending(true);
    setNotice(null);
    try {
      setCatalog(await request('/telegram/chats/refresh', 'POST'));
      setTopics({});
    } catch (error) { setNotice({ text: error.message }); }
    finally { setPending(false); }
  }

  return <>
    <PageHeading title="Telegram sources" description="Choose which groups, channels, and forum topics Telbot watches."
      action={<button className="button primary" onClick={save} disabled={pending}>Save selection</button>} />
    <Message {...notice} />
    {!state.connected && <div className="message info"><Radio size={18} /><span>Connect Telegram to see all groups and their topics.</span><button className="button secondary" onClick={openSetup}>Open setup</button></div>}
    <section className="panel">
      <div className="panel-header"><div><h2>Chats <span className="count">{count} selected</span></h2><p>Open a forum group to select individual topics.</p></div>
        <div className="actions"><label className="search"><Search size={18} /><input aria-label="Search chats" placeholder="Search chats" value={query} onChange={event => setQuery(event.target.value)} /></label>
          {state.connected && <button className="icon-button" aria-label="Refresh Telegram chats" title="Refresh chats" disabled={pending} onClick={reloadCatalog}><RefreshCw size={18} /></button>}</div>
      </div>
      {visible.length === 0 ? <Empty title={query ? 'No matching chats' : 'No Telegram chats loaded'} description={query ? 'Try another chat name.' : 'Connect your Telegram account to load chats.'} /> :
        <div className="source-list">{visible.map(chat => {
          const selection = selected[chat.id];
          const isExpanded = selection && expanded === chat.id;
          const topicCount = selection?.topics.length ?? 0;
          return <section className="source-item" key={chat.id}>
            <div className="source-row">
              <label className="source-check"><input type="checkbox" checked={!!selection} onChange={event => select(chat, event.target.checked)} />
                <span className="stat-icon blue">{chat.isForum ? <Hash size={17} /> : <Radio size={17} />}</span>
                <span><strong>{chat.name}</strong><small>{chat.username ? `@${chat.username}` : chat.isForum ? 'Forum group' : 'Telegram chat'}</small></span></label>
              {chat.isForum && selection && <button className="button secondary topic-button" aria-expanded={!!isExpanded} onClick={() => loadTopics(chat)}><ListFilter size={16} />{restricted[chat.id] ? `${topicCount} selected topics` : 'All topics'}<ChevronDown size={16} /></button>}
            </div>
            {isExpanded && <div className="topic-panel">
              <div className="segmented" aria-label={`Topic mode for ${chat.name}`}>
                <button type="button" aria-pressed={!restricted[chat.id]} onClick={() => { setRestricted(before => ({ ...before, [chat.id]: false })); selectTopics(chat.id, []); }}>All topics</button>
                <button type="button" aria-pressed={!!restricted[chat.id]} onClick={() => setRestricted(before => ({ ...before, [chat.id]: true }))}>Selected topics</button>
              </div>
              {restricted[chat.id] && (loadingTopics === chat.id ? <p className="muted">Loading topics…</p> :
                <div className="topic-list">{(topics[chat.id] ?? selection.topics.map(id => ({ id, title: `Topic ${id}` }))).map(topic => <label key={topic.id}>
                  <input type="checkbox" checked={selection.topics.includes(topic.id)} onChange={event => selectTopics(chat.id,
                    event.target.checked ? [...selection.topics, topic.id] : selection.topics.filter(id => id !== topic.id))} /> {topic.title}
                </label>)}
                {!topics[chat.id]?.length && !selection.topics.length && <p className="muted">{state.connected ? 'No topics are available for this group.' : 'Connect Telegram to see the topic list.'}</p>}
              </div>)}
            </div>}
          </section>;
        })}</div>}
    </section>
  </>;
}
