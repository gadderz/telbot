import React, { useEffect, useState } from 'react';
import { Clock3, ExternalLink, Search } from 'lucide-react';
import { Destinations, Empty, Message, PageHeading, request } from './ui.jsx';

export default function History() {
  const [items, setItems] = useState([]);
  const [query, setQuery] = useState('');
  const [loaded, setLoaded] = useState(false);
  const [error, setError] = useState('');
  useEffect(() => {
    let active = true;
    async function load() {
      try {
        const data = await request('/history');
        if (active) { setItems(data); setError(''); }
      } catch (failure) { if (active) setError(failure.message); }
      finally { if (active) setLoaded(true); }
    }
    load();
    const timer = setInterval(load, 4000);
    return () => { active = false; clearInterval(timer); };
  }, []);
  const visible = items.filter(item => `${item.source} ${item.message} ${item.matches.map(rule => rule.name).join(' ')} ${(item.discordNames ?? []).join(' ')}`.toLowerCase().includes(query.trim().toLowerCase()));
  return <>
    <PageHeading title="Alert history" description="Matching offers captured on this PC in the last 24 hours." />
    <Message text={error} />
    <section className="panel">
      <div className="panel-header"><div><h2>Recent offers <span className="count">{items.length}</span></h2></div>
        <label className="search"><Search size={18} /><input aria-label="Search offers" value={query} onChange={event => setQuery(event.target.value)} placeholder="Search offers" /></label>
      </div>
      {visible.length === 0 ? <Empty title={!loaded ? 'Loading history…' : query ? 'No matching offers' : 'No recent offers'}
        description={!loaded ? '' : query ? 'Try another term or source.' : 'Offers will appear here as Telbot matches them.'} /> :
        <div className="history-list">{visible.map(item => <article className="history-item" key={item.id}>
          <div className="history-heading"><div><h3>{item.source}</h3><span><Clock3 size={14} />{new Date(item.receivedAt).toLocaleString()}</span></div>
            {item.link && <a className="button secondary" href={item.link} target="_blank" rel="noreferrer">Open Telegram <ExternalLink size={15} /></a>}</div>
          <p>{item.message}</p><div className="history-rules">{item.matches.map((rule, index) => <span className="chip" key={`${rule.name}${index}`}>{rule.name}</span>)}
            <Destinations value={item.matches.reduce((bits, rule) => bits | rule.destinations, 0)} discordNames={item.discordNames} /></div>
        </article>)}</div>}
    </section>
  </>;
}
