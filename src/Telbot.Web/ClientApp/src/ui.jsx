import React from 'react';
import { AlertCircle, Check, ChevronDown, Hash, Monitor, Send } from 'lucide-react';

export async function request(path, method = 'GET', body) {
  const response = await fetch(`/api${path}`, {
    method,
    headers: { 'X-Telbot-Client': 'dashboard', ...(body === undefined ? {} : { 'Content-Type': 'application/json' }) },
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  if (!response.ok) {
    const result = await response.json().catch(() => null);
    throw new Error(result?.error ?? `Request failed (${response.status}).`);
  }
  return response.status === 204 ? null : await response.json().catch(() => null);
}

export function Message({ text, success = false }) {
  if (!text) return null;
  const Icon = success ? Check : AlertCircle;
  return <div role={success ? 'status' : 'alert'} className={`message ${success ? 'success' : ''}`}><Icon size={18} />{text}</div>;
}

export function PageHeading({ title, description, action }) {
  return <header className="page-heading"><div><h1>{title}</h1><p>{description}</p></div>{action}</header>;
}

export function Empty({ title, description, action }) {
  return <div className="empty"><Hash size={24} /><h3>{title}</h3><p>{description}</p>{action}</div>;
}

export function Destinations({ value, discordNames, muted = false }) {
  return <div className="destinations">
    {(value & 1) !== 0 && <span className={`chip windows ${muted ? 'inactive' : ''}`}><Monitor size={14} />Windows</span>}
    {(value & 2) !== 0 && (discordNames ?? ['Discord']).map(name => <span key={name} title={name}
      className={`chip discord ${muted ? 'inactive' : ''}`}><Send size={14} /><span>{name}</span></span>)}
    {value === 0 && <span className="muted">None</span>}
  </div>;
}

export function Field({ label, help, children }) {
  return <label className="field"><span>{label}</span>{children}{help && <small>{help}</small>}</label>;
}

export function Select({ children, ...props }) {
  return <span className="select-wrap"><select {...props}>{children}</select><ChevronDown size={15} /></span>;
}

export function Toggle({ checked, onChange, label, disabled }) {
  return <button type="button" role="switch" aria-label={label} aria-checked={checked}
    disabled={disabled} onClick={() => onChange(!checked)} className={`switch ${checked ? 'on' : ''}`}><span /></button>;
}

export const parseLines = value => value.split('\n').map(line => line.trim()).filter(Boolean);
