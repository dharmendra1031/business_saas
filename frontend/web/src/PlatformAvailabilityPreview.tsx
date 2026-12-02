import { useEffect, useState } from 'react'
import {
  Building2, ChevronRight, Eye, Megaphone, Package,
  RefreshCw, ShieldCheck, Wrench
} from 'lucide-react'
import { api, post, SessionExpiredError } from './api'
import PlatformBusinessSubtypes from './PlatformBusinessSubtypes'

export type AvailabilityView = 'types' | 'modules' | 'maintenance' | 'announcements'
type ReleaseState = 'Available' | 'Coming Soon' | 'Under Construction' | 'Paused' | 'Retired'
type NoticeLevel = 'Information' | 'Warning' | 'Critical'

const releaseStates: { state: ReleaseState; summary: string }[] = [
  { state: 'Available', summary: 'Can be offered after server checks' },
  { state: 'Coming Soon', summary: 'Show availability notice; do not provision' },
  { state: 'Under Construction', summary: 'Visible as in development; do not provision' },
  { state: 'Paused', summary: 'Stop new provisioning; protect existing tenants' },
  { state: 'Retired', summary: 'No new provisioning; migration policy required' }
]


const viewDetails = {
  types: { title: 'Business Type Availability', description: 'Control which installed business types can accept new provisioning.', Icon: Building2 },
  modules: { title: 'Module Release Status', description: 'Control installed modules with audited server-side write gates.', Icon: Package },
  maintenance: { title: 'Maintenance Management', description: 'Schedule global maintenance with a defined operating mode and time window.', Icon: Wrench },
  announcements: { title: 'Announcements & Status Messages', description: 'Publish time-limited public platform notices.', Icon: Megaphone }
} as const

function StateBadge({ state }: { state: ReleaseState }) {
  const css = state === 'Available' ? 'is-available' : state === 'Paused' || state === 'Retired' ? 'is-paused' : 'is-pending'
  return <span className={`release-state-badge ${css}`}>{state}</span>
}

type TypeControl = { id: number; code: string; name: string; isSupported: boolean;
  releaseState: ReleaseState; releaseRevision: number; canProvision: boolean; canRelease?: boolean; releaseScope?: string | null }

function BusinessTypePreview() {
  const [types, setTypes] = useState<TypeControl[]>([])
  const [selected, setSelected] = useState<number | null>(null)
  const [desiredStatus, setDesiredStatus] = useState<ReleaseState>('Available')
  const [reason, setReason] = useState('')
  const [search, setSearch] = useState('')
  const [loading, setLoading] = useState(true)
  const [loadFailed, setLoadFailed] = useState(false)
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [reload, setReload] = useState(0)
  const current = types.find(x => x.id === selected)
  const visible = types.filter(x => x.name.toLowerCase().includes(search.toLowerCase()) ||
    x.code.toLowerCase().includes(search.toLowerCase()))

  useEffect(() => {
    let active = true
    setLoading(true)
    setLoadFailed(false)
    setError('')
    setNotice('')
    api<TypeControl[]>('/platform/business-type-controls')
      .then(rows => {
        if (!active) return
        setTypes(rows)
        setSelected(previous => rows.some(x => x.id === previous) ? previous : rows[0]?.id ?? null)
      })
      .catch(cause => {
        if (!active || cause instanceof SessionExpiredError) return
        setTypes([])
        setLoadFailed(true)
        setError(cause instanceof Error ? cause.message : 'Unable to load business type policies.')
      })
      .finally(() => { if (active) setLoading(false) })
    return () => { active = false }
  }, [reload])

  useEffect(() => {
    if (current) setDesiredStatus(current.releaseState)
  }, [selected, current?.releaseRevision])

  async function save() {
    if (!current || saving || loading || loadFailed || desiredStatus === current.releaseState || reason.trim().length < 10) return
    setSaving(true)
    setError('')
    setNotice('')
    let writeAcknowledged = false
    try {
      await post(`/platform/business-type-controls/${current.code}/release`, {
        state: desiredStatus, expectedRevision: current.releaseRevision, reason: reason.trim()
      })
      writeAcknowledged = true
      const rows = await api<TypeControl[]>('/platform/business-type-controls')
      const verified = rows.find(x => x.id === current.id)
      setTypes(rows)
      if (!verified || verified.releaseState !== desiredStatus || verified.releaseRevision !== current.releaseRevision + 1)
        throw new Error('Saved policy could not be confirmed. Refresh and review the latest state.')
      setReason('')
      setNotice(`${current.name} release policy saved and audited.`)
    } catch (cause) {
      setLoadFailed(true)
      if (!(cause instanceof SessionExpiredError))
        setError(writeAcknowledged ? 'Save acknowledged, but readback could not be verified. Refresh before retrying.' :
          `${cause instanceof Error ? cause.message : 'Unable to save release policy.'} Refresh before retrying.`)
    } finally { setSaving(false) }
  }

  return <>
    <div className="alert alert-info" role="status">
      Live policy for <strong>new business creation only.</strong> Existing businesses remain accessible.
      Only installed, verified types can be Available; a policy cannot install a new business module.
    </div>
    {error && <div className="alert alert-danger" role="alert">{error}</div>}
    {notice && <div className="alert alert-success" role="status">{notice}</div>}
    <div className="release-layout">
      <section className="release-list" aria-label="Business type catalogue">
        <div className="release-panel-heading"><h3>Business Types</h3><span>Live policy</span></div>
        <div className="release-list-toolbar">
          <label className="visually-hidden" htmlFor="release-business-search">Filter business types</label>
          <input className="form-control" id="release-business-search" type="search"
            placeholder="Filter by name or code" maxLength={80} value={search}
            onChange={event => setSearch(event.target.value)} />
          <button className="btn btn-outline-secondary btn-sm" type="button"
            disabled={loading || saving} onClick={() => setReload(n => n + 1)} aria-label="Refresh business types">
            <RefreshCw size={16} /></button>
        </div>
        {loading ? <p className="release-empty" role="status">Loading policies…</p> :
          loadFailed ? <p className="release-empty">Policy verification required. Refresh business types.</p> :
          visible.length === 0 ? <p className="release-empty">No matching business types.</p> :
          <div className="release-type-list">{visible.map(type => <button key={type.id}
            type="button" disabled={saving || loading || loadFailed} onClick={() => { setSelected(type.id); setNotice(''); setReason('') }}
            className={`release-type-item${type.id === selected ? ' is-selected' : ''}`}
            aria-pressed={type.id === selected}>
            <span className="release-type-symbol"><Building2 size={19} /></span>
            <span><strong>{type.name}</strong><small>{type.code} · {type.releaseState}
              {type.canProvision ? ' · Accepting new businesses' : ' · Provisioning blocked'}</small></span>
            <ChevronRight size={17} aria-hidden="true" />
          </button>)}</div>}
      </section>
      <section className="release-editor" aria-label="Business type release policy">
        <div className="release-panel-heading"><h3>Release Policy</h3><span>Server enforced</span></div>
        {current ? <>
          <div className="release-selected"><strong>{current.name}</strong>
            <small>{current.code} · v{current.releaseRevision}{current.releaseScope ? ' · ' + current.releaseScope : ''}</small></div>
          <label className="form-label" htmlFor="release-type-status">New business availability</label>
          <select id="release-type-status" className="form-select" value={desiredStatus}
            disabled={saving || loading || loadFailed} onChange={event => setDesiredStatus(event.target.value as ReleaseState)}>
            {releaseStates.map(entry => <option key={entry.state} value={entry.state}
              disabled={entry.state === 'Available' && !(current.canRelease ?? (current.isSupported && current.code === 'RETAIL'))}>
              {entry.state}</option>)}
          </select>
          <div className="release-preview-card">
            <span className="release-preview-label"><Eye size={14} /> Current: {current.releaseState}</span>
            <StateBadge state={desiredStatus} />
            <p>{releaseStates.find(x => x.state === desiredStatus)?.summary}</p>
            <small>This only affects future provisioning, not existing tenant access.</small>
          </div>
          <label className="form-label mt-3" htmlFor="release-type-reason">Reason for change</label>
          <textarea id="release-type-reason" className="form-control" rows={2}
            maxLength={200} value={reason} disabled={saving || loading || loadFailed} onChange={event => setReason(event.target.value)}
            placeholder="Explain the release change for the audit log" />
          <button type="button" className="btn btn-primary mt-2"
            disabled={saving || loading || loadFailed || desiredStatus === current.releaseState || reason.trim().length < 10}
            onClick={() => void save()}>{saving ? 'Saving…' : 'Apply release policy'}</button>
        </> : <p className="release-empty">Choose a business type to manage its availability.</p>}
      </section>
    </div>
  </>
}

type ModuleControl = { code: string; name: string; installed: boolean; releaseState: ReleaseState;
  revision: number; canOperate: boolean }

function ModuleReleasePreview() {
  const [modules, setModules] = useState<ModuleControl[]>([])
  const [selected, setSelected] = useState('CATALOG')
  const [desiredStatus, setDesiredStatus] = useState<ReleaseState>('Available')
  const [reason, setReason] = useState('')
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [busy, setBusy] = useState(false)
  const [loading, setLoading] = useState(true)
  const [loadFailed, setLoadFailed] = useState(false)
  const [reload, setReload] = useState(0)
  const current = modules.find(x => x.code === selected)
  useEffect(() => {
    let active = true
    setLoading(true)
    setLoadFailed(false)
    setError('')
    setNotice('')
    api<ModuleControl[]>('/platform/module-controls').then(items => {
      if (!active) return
      setModules(items)
      setSelected(previous => items.some(x => x.code === previous) ? previous : items[0]?.code ?? '')
    }).catch(cause => {
      if (active && !(cause instanceof SessionExpiredError)) {
        setModules([])
        setLoadFailed(true)
        setError(cause instanceof Error ? cause.message : 'Unable to load module policies.')
      }
    }).finally(() => { if (active) setLoading(false) })
    return () => { active = false }
  }, [reload])
  useEffect(() => {
    if (current) setDesiredStatus(current.releaseState)
  }, [selected, current?.revision])

  async function save() {
    if (!current || busy || loading || loadFailed || reason.trim().length < 10 || desiredStatus === current.releaseState) return
    setBusy(true); setError(''); setNotice('')
    let writeAcknowledged = false
    try {
      await post(`/platform/module-controls/${current.code}/release`, {
        state: desiredStatus, expectedRevision: current.revision, reason: reason.trim()
      })
      writeAcknowledged = true
      const items = await api<ModuleControl[]>('/platform/module-controls')
      const verified = items.find(x => x.code === current.code)
      setModules(items)
      if (!verified || verified.releaseState !== desiredStatus || verified.revision !== current.revision + 1)
        throw new Error('Saved policy could not be confirmed. Refresh and review the latest state.')
      setReason('')
      setNotice(`${current.name} release policy applied. New writes now follow the published state.`)
    } catch (cause) {
      setLoadFailed(true)
      if (!(cause instanceof SessionExpiredError))
        setError(writeAcknowledged ? 'Save acknowledged, but readback could not be verified. Refresh before retrying.' :
          `${cause instanceof Error ? cause.message : 'Unable to update the module policy.'} Refresh before retrying.`)
    } finally { setBusy(false) }
  }

  return <>
    <div className="alert alert-info" role="status">
      Live server module controls. A paused module blocks new writes but preserves historical records.
      Subscription, role and tenant checks still apply. Disabled modules cannot be activated
      unless their backend workflow is installed.
    </div>
    {error && <div className="alert alert-danger" role="alert">{error}</div>}
    {notice && <div className="alert alert-success" role="status">{notice}</div>}
    <div className="release-layout">
      <section className="release-list" aria-label="Installed module registry">
        <div className="release-panel-heading"><h3>Module Families</h3><span>Server registry</span></div>
        <button type="button" className="btn btn-outline-secondary btn-sm mb-2" disabled={busy || loading}
          onClick={() => setReload(n => n + 1)} aria-label="Refresh module policies"><RefreshCw size={16} /> Refresh</button>
        {loading ? <p className="release-empty" role="status">Loading policies…</p> :
          loadFailed ? <p className="release-empty">Policy verification required. Refresh module policies.</p> :
          modules.length === 0 ? <p className="release-empty">No modules registered.</p> :
          <div className="release-type-list">{modules.map(module => <button key={module.code}
          type="button" className={`release-type-item${selected === module.code ? ' is-selected' : ''}`}
          aria-pressed={selected === module.code} disabled={busy || loading || loadFailed}
          onClick={() => { setSelected(module.code); setReason(''); setNotice('') }}>
          <span className="release-type-symbol"><Package size={18} /></span>
          <span><strong>{module.name}</strong>
            <small>{module.code} · {module.releaseState}
              {!module.installed ? ' · Not installed' : module.canOperate ? ' · Writes enabled' : ' · Writes blocked'}</small>
          </span>
          <ChevronRight size={17} /></button>)}</div>}
      </section>
      <section className="release-editor" aria-label="Module release policy">
        <div className="release-panel-heading"><h3>Module Policy</h3><span>Server enforced</span></div>
        {current ? <>
          <div className="release-selected"><strong>{current.name}</strong>
            <small>{current.code} · Revision {current.revision}</small></div>
          <label className="form-label" htmlFor="release-module-status">Module state</label>
          <select className="form-select" id="release-module-status" value={desiredStatus}
            disabled={busy || loading || loadFailed} onChange={event => setDesiredStatus(event.target.value as ReleaseState)}>
            {releaseStates.map(entry => <option key={entry.state} value={entry.state}
              disabled={entry.state === 'Available' && !current.installed}>{entry.state}</option>)}
          </select>
          <div className="release-preview-card">
            <span className="release-preview-label"><Eye size={14} /> Current: {current.releaseState}</span>
            <StateBadge state={desiredStatus} />
            <p>{desiredStatus === 'Available' ? 'Allow mapped writes after server checks.' :
              'Block mapped new writes; existing records remain available subject to authorization.'}</p>
            <small>New operations require the module, an active subscription and correct user permissions.</small>
          </div>
          <label className="form-label mt-3" htmlFor="release-module-reason">Audit reason</label>
          <textarea id="release-module-reason" className="form-control" rows={2} maxLength={200}
            value={reason} disabled={busy || loading || loadFailed} onChange={event => setReason(event.target.value)}
            placeholder="Why is this module changing state?" />
          <button type="button" className="btn btn-primary mt-2"
            disabled={busy || loading || loadFailed || reason.trim().length < 10 || desiredStatus === current.releaseState}
            onClick={() => void save()}>{busy ? 'Saving…' : 'Apply module policy'}</button>
        </> : <p className="release-empty">No modules registered.</p>}
      </section>
    </div>
  </>
}

type MaintenanceRow = { id: number; mode: string; title: string; message: string;
  startUtc: string; endUtc: string; isCancelled: boolean }
type AnnouncementRow = { id: number; level: string; title: string; message: string;
  startUtc: string; endUtc: string; isArchived: boolean }

function utc(value: string): string { return new Date(value).toISOString() }

// Local display clock, only while the relevant Super Admin history is open.
function useHistoryClock() {
  const [now, setNow] = useState(Date.now)
  useEffect(() => {
    const tick = () => setNow(Date.now())
    const timer = window.setInterval(tick, 1000)
    document.addEventListener('visibilitychange', tick)
    return () => {
      window.clearInterval(timer)
      document.removeEventListener('visibilitychange', tick)
    }
  }, [])
  return now
}

function windowStatus(row: { startUtc: string; endUtc: string }, now: number) {
  const start = Date.parse(row.startUtc), end = Date.parse(row.endUtc)
  if (!Number.isFinite(start) || !Number.isFinite(end) || end <= start) return 'Time unavailable'
  return now >= end ? 'Expired' : now < start ? 'Scheduled' : 'Active'
}

function MaintenancePreview() {
  const [rows, setRows] = useState<MaintenanceRow[]>([])
  const now = useHistoryClock()
  const [mode, setMode] = useState<'NoticeOnly' | 'ReadOnly' | 'Unavailable'>('NoticeOnly')
  const [title, setTitle] = useState('Scheduled platform update')
  const [message, setMessage] = useState('We are updating this service. Please check back shortly.')
  const [reason, setReason] = useState('')
  const [starts, setStarts] = useState('')
  const [ends, setEnds] = useState('')
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [busy, setBusy] = useState(false)
  const [reload, setReload] = useState(0)
  const [loading, setLoading] = useState(true)
  const [loadFailed, setLoadFailed] = useState(false)
  useEffect(() => {
    let active = true
    setLoading(true); setLoadFailed(false); setError(''); setNotice('')
    api<MaintenanceRow[]>('/platform/maintenance').then(data => {
      if (active) setRows(data)
    }).catch(cause => {
      if (!active) return
      setRows([]); setLoadFailed(true)
      if (!(cause instanceof SessionExpiredError))
        setError(cause instanceof Error ? cause.message : 'Unable to load maintenance history.')
    }).finally(() => { if (active) setLoading(false) })
    return () => { active = false }
  }, [reload])

  const validRange = starts !== '' && ends !== '' && Date.parse(starts) < Date.parse(ends) &&
    Date.parse(ends) - Date.parse(starts) <= 24 * 60 * 60 * 1000
  async function save() {
    if (busy || loading || loadFailed || !validRange || title.trim().length < 3 ||
      message.trim().length < 10 || reason.trim().length < 10) return
    setBusy(true); setError(''); setNotice('')
    let acknowledged = false
    try {
      const request = {
        mode, title: title.trim(), message: message.trim(), reason: reason.trim(),
        startUtc: utc(starts), endUtc: utc(ends)
      }
      const saved = await post<MaintenanceRow>('/platform/maintenance', request)
      acknowledged = true
      const data = await api<MaintenanceRow[]>('/platform/maintenance')
      const confirmed = data.find(x => x.id === saved.id)
      setRows(data)
      if (!confirmed || confirmed.isCancelled || confirmed.mode !== request.mode ||
        confirmed.title !== request.title || confirmed.message !== request.message ||
        Date.parse(confirmed.startUtc) !== Date.parse(request.startUtc) ||
        Date.parse(confirmed.endUtc) !== Date.parse(request.endUtc))
        throw new Error('Saved record could not be confirmed.')
      setNotice('Maintenance window scheduled, verified and audited.')
      setReason('')
    } catch (cause) {
      setLoadFailed(true)
      if (!(cause instanceof SessionExpiredError))
        setError(acknowledged ? 'Save acknowledged, but readback could not be verified. Refresh before retrying.' :
          `${cause instanceof Error ? cause.message : 'Unable to save.'} Refresh before retrying.`)
    } finally { setBusy(false) }
  }
  async function cancel(id: number) {
    if (busy || loading || loadFailed || reason.trim().length < 10) return
    setBusy(true); setError(''); setNotice('')
    let acknowledged = false
    try {
      await post(`/platform/maintenance/${id}/cancel`, { reason: reason.trim() })
      acknowledged = true
      const data = await api<MaintenanceRow[]>('/platform/maintenance')
      setRows(data)
      if (!data.some(x => x.id === id && x.isCancelled))
        throw new Error('Updated record could not be confirmed.')
      setNotice('Maintenance cancellation verified.')
      setReason('')
    } catch (cause) {
      setLoadFailed(true)
      if (!(cause instanceof SessionExpiredError))
        setError(acknowledged ? 'Update acknowledged, but readback could not be verified. Refresh before retrying.' :
          `${cause instanceof Error ? cause.message : 'Unable to update.'} Refresh before retrying.`)
    } finally { setBusy(false) }
  }

  return <>
    <div className="alert alert-info" role="status">
      Live global maintenance. <strong>Notice Only</strong> displays a banner;
      <strong> Read Only</strong> blocks tenant writes; <strong>Unavailable</strong> blocks
      tenant operations. Platform recovery, sign-in and health endpoints stay accessible.
      Scope-specific maintenance is not enabled yet.
    </div>
    {error && <div role="alert" className="alert alert-danger">{error}</div>}
    {notice && <div role="status" className="alert alert-success">{notice}</div>}
    <div className="release-layout">
      <section className="release-editor release-editor-wide">
        <div className="release-panel-heading"><h3>Schedule Global Maintenance</h3><span>Audited</span></div>
        <div className="release-form-grid">
          <div><label className="form-label" htmlFor="maintenance-mode">Mode</label>
            <select id="maintenance-mode" className="form-select" value={mode}
              onChange={event => setMode(event.target.value as typeof mode)}>
              <option value="NoticeOnly">Notice Only</option>
              <option value="ReadOnly">Read Only</option>
              <option value="Unavailable">Unavailable</option>
            </select></div>
          <div><label className="form-label" htmlFor="maintenance-start">Start (local time)</label>
            <input type="datetime-local" id="maintenance-start" className="form-control"
              value={starts} onChange={event => setStarts(event.target.value)} /></div>
          <div><label className="form-label" htmlFor="maintenance-end">End (local time)</label>
            <input type="datetime-local" id="maintenance-end" className="form-control"
              value={ends} onChange={event => setEnds(event.target.value)} /></div>
          <div className="release-field-wide"><label className="form-label" htmlFor="maintenance-title">Public heading</label>
            <input id="maintenance-title" className="form-control" maxLength={100}
              value={title} onChange={event => setTitle(event.target.value)} /></div>
          <div className="release-field-wide"><label className="form-label" htmlFor="maintenance-message">Public message</label>
            <textarea id="maintenance-message" rows={3} className="form-control" maxLength={300}
              value={message} onChange={event => setMessage(event.target.value)} /></div>
          <div className="release-field-wide"><label className="form-label" htmlFor="maintenance-reason">Operator reason (required for schedule and cancellation)</label>
            <textarea id="maintenance-reason" rows={2} className="form-control" maxLength={200}
              value={reason} onChange={event => setReason(event.target.value)} /></div>
        </div>
        <p className="release-input-hint">Windows must begin within 30 days and last no longer than 24 hours. UTC is calculated from the browser's local time.</p>
        <button type="button" className="btn btn-primary"
          disabled={busy || loading || loadFailed || !validRange || title.trim().length < 3 ||
            message.trim().length < 10 || reason.trim().length < 10}
          onClick={() => void save()}>{busy ? 'Saving…' : 'Schedule maintenance'}</button>
      </section>
      <aside className="release-editor" aria-label="Maintenance window history">
        <div className="release-panel-heading"><h3>Maintenance History</h3><span>Latest 30</span></div>
        <button type="button" className="btn btn-outline-secondary btn-sm mb-2"
          disabled={busy || loading} onClick={() => setReload(n => n + 1)}
          aria-label="Refresh maintenance history"><RefreshCw size={16} /> Refresh</button>
        {loading ? <p role="status">Loading history…</p> :
          loadFailed ? <p>History verification required. Refresh before making changes.</p> :
          rows.length === 0 ? <p>No maintenance windows scheduled.</p> : rows.map(row =>
          <div className="release-preview-card" key={row.id}>
            <strong>{row.title}</strong>
            <p>{row.mode} · {row.isCancelled ? 'Cancelled' : windowStatus(row, now)}</p>
            <small>{new Date(row.startUtc).toLocaleString()} — {new Date(row.endUtc).toLocaleString()}</small>
            {!row.isCancelled && <button type="button" className="btn btn-outline-danger btn-sm mt-2"
              disabled={busy || loading || loadFailed || reason.trim().length < 10}
              onClick={() => void cancel(row.id)}>Cancel window</button>}
          </div>)}
      </aside>
    </div>
  </>
}

function AnnouncementsPreview() {
  const [rows, setRows] = useState<AnnouncementRow[]>([])
  const now = useHistoryClock()
  const [level, setLevel] = useState<NoticeLevel>('Information')
  const [title, setTitle] = useState('Platform update')
  const [message, setMessage] = useState('We have an update to share.')
  const [reason, setReason] = useState('')
  const [starts, setStarts] = useState('')
  const [ends, setEnds] = useState('')
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [busy, setBusy] = useState(false)
  const [reload, setReload] = useState(0)
  const [loading, setLoading] = useState(true)
  const [loadFailed, setLoadFailed] = useState(false)
  useEffect(() => {
    let active = true
    setLoading(true); setLoadFailed(false); setError(''); setNotice('')
    api<AnnouncementRow[]>('/platform/announcements').then(data => {
      if (active) setRows(data)
    }).catch(cause => {
      if (!active) return
      setRows([]); setLoadFailed(true)
      if (!(cause instanceof SessionExpiredError))
        setError(cause instanceof Error ? cause.message : 'Unable to load announcements history.')
    }).finally(() => { if (active) setLoading(false) })
    return () => { active = false }
  }, [reload])
  const validRange = starts !== '' && ends !== '' && Date.parse(starts) < Date.parse(ends) &&
    Date.parse(ends) - Date.parse(starts) <= 24 * 60 * 60 * 1000
  async function publish() {
    if (busy || loading || loadFailed || !validRange || title.trim().length < 3 ||
      message.trim().length < 10 || reason.trim().length < 10) return
    setBusy(true); setError(''); setNotice('')
    let acknowledged = false
    try {
      const request = {
        level, title: title.trim(), message: message.trim(), reason: reason.trim(),
        startUtc: utc(starts), endUtc: utc(ends)
      }
      const saved = await post<AnnouncementRow>('/platform/announcements', request)
      acknowledged = true
      const data = await api<AnnouncementRow[]>('/platform/announcements')
      const confirmed = data.find(x => x.id === saved.id)
      setRows(data)
      if (!confirmed || confirmed.isArchived || confirmed.level !== request.level ||
        confirmed.title !== request.title || confirmed.message !== request.message ||
        Date.parse(confirmed.startUtc) !== Date.parse(request.startUtc) ||
        Date.parse(confirmed.endUtc) !== Date.parse(request.endUtc))
        throw new Error('Saved record could not be confirmed.')
      setNotice('Announcement published, verified and audited.')
      setReason('')
    } catch (cause) {
      setLoadFailed(true)
      if (!(cause instanceof SessionExpiredError))
        setError(acknowledged ? 'Save acknowledged, but readback could not be verified. Refresh before retrying.' :
          `${cause instanceof Error ? cause.message : 'Unable to save.'} Refresh before retrying.`)
    } finally { setBusy(false) }
  }
  async function archive(id: number) {
    if (busy || loading || loadFailed || reason.trim().length < 10) return
    setBusy(true); setError(''); setNotice('')
    let acknowledged = false
    try {
      await post(`/platform/announcements/${id}/archive`, { reason: reason.trim() })
      acknowledged = true
      const data = await api<AnnouncementRow[]>('/platform/announcements')
      setRows(data)
      if (!data.some(x => x.id === id && x.isArchived))
        throw new Error('Updated record could not be confirmed.')
      setNotice('Announcement archival verified.')
      setReason('')
    } catch (cause) {
      setLoadFailed(true)
      if (!(cause instanceof SessionExpiredError))
        setError(acknowledged ? 'Update acknowledged, but readback could not be verified. Refresh before retrying.' :
          `${cause instanceof Error ? cause.message : 'Unable to update.'} Refresh before retrying.`)
    } finally { setBusy(false) }
  }

  return <>
    <div className="alert alert-info" role="status">
      Real public in-app announcements, scheduled using UTC. This version is for
      <strong> all visitors</strong>; targeted audiences and email delivery are not yet enabled.
    </div>
    {error && <div role="alert" className="alert alert-danger">{error}</div>}
    {notice && <div role="status" className="alert alert-success">{notice}</div>}
    <div className="release-layout">
      <section className="release-editor release-editor-wide">
        <div className="release-panel-heading"><h3>Publish Public Notice</h3><span>Audited</span></div>
        <div className="release-form-grid">
          <div><label className="form-label" htmlFor="notice-severity">Severity</label>
            <select id="notice-severity" className="form-select" value={level}
              onChange={event => setLevel(event.target.value as NoticeLevel)}>
              <option>Information</option><option>Warning</option><option>Critical</option>
            </select></div>
          <div><label className="form-label" htmlFor="notice-start">Start (local time)</label>
            <input type="datetime-local" id="notice-start" className="form-control"
              value={starts} onChange={event => setStarts(event.target.value)} /></div>
          <div><label className="form-label" htmlFor="notice-end">End (local time)</label>
            <input type="datetime-local" id="notice-end" className="form-control"
              value={ends} onChange={event => setEnds(event.target.value)} /></div>
          <div className="release-field-wide"><label className="form-label" htmlFor="notice-title">Title</label>
            <input id="notice-title" className="form-control" maxLength={100}
              value={title} onChange={event => setTitle(event.target.value)} /></div>
          <div className="release-field-wide"><label className="form-label" htmlFor="notice-text">Message</label>
            <textarea id="notice-text" className="form-control" rows={3} maxLength={300}
              value={message} onChange={event => setMessage(event.target.value)} /></div>
          <div className="release-field-wide"><label className="form-label" htmlFor="notice-reason">Operator reason (required)</label>
            <textarea id="notice-reason" className="form-control" rows={2} maxLength={200}
              value={reason} onChange={event => setReason(event.target.value)} /></div>
        </div>
        <button type="button" className="btn btn-primary mt-2"
          disabled={busy || loading || loadFailed || !validRange || title.trim().length < 3 ||
            message.trim().length < 10 || reason.trim().length < 10}
          onClick={() => void publish()}>{busy ? 'Publishing…' : 'Publish announcement'}</button>
      </section>
      <aside className="release-editor" aria-label="Announcement history">
        <div className="release-panel-heading"><h3>Announcements</h3><span>Latest 30</span></div>
        <button type="button" className="btn btn-outline-secondary btn-sm mb-2"
          disabled={busy || loading} onClick={() => setReload(n => n + 1)}
          aria-label="Refresh announcements history"><RefreshCw size={16} /> Refresh</button>
        {loading ? <p role="status">Loading history…</p> :
          loadFailed ? <p>History verification required. Refresh before making changes.</p> :
          rows.length === 0 ? <p>No published notices.</p> : rows.map(row =>
          <div className="release-preview-card" key={row.id}>
            <strong>{row.title}</strong><p>{row.message}</p>
            <small>{row.level} · {row.isArchived ? 'Archived' : windowStatus(row, now)} · {new Date(row.startUtc).toLocaleString()} — {new Date(row.endUtc).toLocaleString()}</small>
            {!row.isArchived && <button type="button" className="btn btn-outline-secondary btn-sm mt-2"
              disabled={busy || loading || loadFailed || reason.trim().length < 10}
              onClick={() => void archive(row.id)}>Archive</button>}
          </div>)}
      </aside>
    </div>
  </>
}

export default function PlatformAvailabilityPreview({ view }: { view: AvailabilityView }) {
  const [manageSubtypes, setManageSubtypes] = useState(false)
  const definition = viewDetails[view]
  const Icon = definition.Icon
  return <div className="platform-release-controls">
    <div className="platform-preview-panel-title">
      <span className="platform-preview-panel-icon"><Icon size={20} /></span>
      <div><h2>{definition.title}</h2><p>{definition.description}</p></div>
    </div>
    {view === 'types' && <>
      <button type="button" className="btn btn-outline-secondary btn-sm mb-3" onClick={() => setManageSubtypes(value => !value)}>
        {manageSubtypes ? 'Back to business type availability' : 'Manage business subtypes'}
      </button>
      {manageSubtypes ? <PlatformBusinessSubtypes /> : <BusinessTypePreview />}
    </>}
    {view === 'modules' && <ModuleReleasePreview />}
    {view === 'maintenance' && <MaintenancePreview />}
    {view === 'announcements' && <AnnouncementsPreview />}
    <div className="release-architecture-note"><ShieldCheck size={17} />
      <span>Server-enforced global module and business-type release controls; global maintenance and time-limited public notices. Market- and tenant-scoped policies remain future work.</span>
    </div>
  </div>
}
