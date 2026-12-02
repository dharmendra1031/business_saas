import { useEffect, useRef, useState } from 'react'
import { api, post, SessionExpiredError } from './api'

type Parent = { id: number; name: string; code: string; releaseState: string }
type Subtype = { id: number; businessTypeId: number; code: string; name: string; isActive: boolean }
const path = '/platform/business-subtypes'

export default function PlatformBusinessSubtypes() {
  const [parents, setParents] = useState<Parent[]>([])
  const [parentId, setParentId] = useState(0)
  const [rows, setRows] = useState<Subtype[]>([])
  const [editing, setEditing] = useState<Subtype | null>(null)
  const [code, setCode] = useState('')
  const [name, setName] = useState('')
  const [isActive, setIsActive] = useState(true)
  const [reason, setReason] = useState('')
  const [search, setSearch] = useState('')
  const [reload, setReload] = useState(0)
  const [loading, setLoading] = useState(true)
  const [failed, setFailed] = useState(false)
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const lock = useRef(false)

  function reset(row: Subtype | null = null) {
    setEditing(row); setCode(row?.code ?? ''); setName(row?.name ?? '')
    setIsActive(row?.isActive ?? true); setReason('')
  }

  useEffect(() => {
    let live = true
    setLoading(true); setFailed(false); setError('')
    api<Parent[]>('/platform/business-type-controls').then(data => {
      if (!live) return
      setParents(data)
      setParentId(old => data.some(row => row.id === old) ? old : data[0]?.id ?? 0)
      if (!data.length) { setFailed(true); setLoading(false) }
    }).catch(cause => {
      if (!live) return
      setFailed(true); setLoading(false)
      if (!(cause instanceof SessionExpiredError)) setError('Unable to load business types. Refresh to retry.')
    })
    return () => { live = false }
  }, [reload])

  useEffect(() => {
    if (!parentId) return
    let live = true
    setLoading(true); setFailed(false); setError(''); setRows([]); reset()
    api<Subtype[]>(path + '?businessTypeId=' + parentId).then(data => {
      if (live) setRows(data)
    }).catch(cause => {
      if (!live) return
      setFailed(true)
      if (!(cause instanceof SessionExpiredError)) setError(cause instanceof Error ? cause.message : 'Unable to load subtypes.')
    }).finally(() => { if (live) setLoading(false) })
    return () => { live = false }
  }, [parentId, reload])

  const blocked = loading || failed || saving || !parentId
  const valid = /^[A-Z0-9-]{2,40}$/.test(code.trim().toUpperCase()) && name.trim().length >= 2 &&
    reason.trim().length >= 10 && (!editing || editing.name !== name.trim() || editing.isActive !== isActive)
  const visible = rows.filter(row => (row.name + ' ' + row.code).toLowerCase().includes(search.trim().toLowerCase()))
  const parent = parents.find(row => row.id === parentId)

  async function save() {
    if (blocked || !valid || lock.current) return
    lock.current = true; setSaving(true); setNotice(''); setError('')
    let acknowledged = false
    const body = { businessTypeId: parentId, code: code.trim().toUpperCase(), name: name.trim(),
      isActive, reason: reason.trim(), expectedName: editing?.name, expectedIsActive: editing?.isActive }
    try {
      const saved = editing ? await api<Subtype>(path + '/' + editing.id, { method: 'PUT', body: JSON.stringify(body) }) :
        await post<Subtype>(path, body)
      acknowledged = true
      const fresh = await api<Subtype[]>(path + '?businessTypeId=' + parentId)
      const confirmed = fresh.find(row => row.id === saved.id)
      setRows(fresh)
      if (!confirmed || confirmed.code !== body.code || confirmed.name !== body.name || confirmed.isActive !== body.isActive)
        throw new Error('Save could not be confirmed.')
      reset(confirmed); setNotice('Subtype saved and audited.')
    } catch (cause) {
      setFailed(true)
      if (!(cause instanceof SessionExpiredError)) setError(acknowledged ?
        'Save acknowledged but readback failed. Refresh before retrying.' :
        (cause instanceof Error ? cause.message : 'Unable to save subtype.') + ' Refresh before retrying.')
    } finally { lock.current = false; setSaving(false) }
  }

  return <section aria-label="Business subtype management">
    <div className="alert alert-info">Classification only. Active subtypes never release unsupported business types or alter existing billing.</div>
    {error && <div className="alert alert-danger" role="alert">{error}</div>}
    {notice && <div className="alert alert-success" role="status">{notice}</div>}
    <div className="release-layout">
      <section className="release-list">
        <div className="release-panel-heading"><h3>Business Subtypes</h3><span>{rows.length} records</span></div>
        <label className="form-label" htmlFor="subtype-parent">Business type</label>
        <select className="form-select" id="subtype-parent" value={parentId} disabled={loading || saving}
          onChange={event => { setParentId(Number(event.target.value)); setSearch(''); setNotice(''); setLoading(true) }}>
          {parents.map(row => <option key={row.id} value={row.id}>{row.name}</option>)}
        </select>
        {parent && <small>{parent.releaseState} — classification does not change release policy.</small>}
        <div className="release-list-toolbar mt-2">
          <input className="form-control" type="search" aria-label="Search business subtypes" placeholder="Search name or code"
            value={search} onChange={event => setSearch(event.target.value)} />
          <button className="btn btn-outline-secondary btn-sm" disabled={saving}
            onClick={() => { setNotice(''); setReload(n => n + 1) }}>Refresh</button>
        </div>
        {loading ? <p role="status">Loading subtypes…</p> : failed ? <p>Refresh required.</p> :
          <div className="release-type-list">{visible.map(row => <button type="button" key={row.id}
            className={'release-type-item' + (editing?.id === row.id ? ' is-selected' : '')}
            disabled={blocked} aria-pressed={editing?.id === row.id} onClick={() => { reset(row); setNotice('') }}>
            <span><strong>{row.name}</strong><small>{row.code} · {row.isActive ? 'Active' : 'Inactive'}</small></span>
          </button>)}{!visible.length && <p>No matching subtypes.</p>}</div>}
      </section>
      <section className="release-editor" aria-label="Subtype editor">
        <div className="release-panel-heading"><h3>{editing ? 'Edit subtype' : 'New subtype'}</h3>
          <button className="btn btn-outline-secondary btn-sm" disabled={blocked} onClick={() => { reset(); setNotice('') }}>New</button></div>
        <label className="form-label" htmlFor="subtype-code">Permanent code</label>
        <input id="subtype-code" className="form-control" maxLength={40} value={code} disabled={blocked || !!editing}
          onChange={event => setCode(event.target.value.toUpperCase())} />
        <label className="form-label mt-2" htmlFor="subtype-name">Name</label>
        <input id="subtype-name" className="form-control" maxLength={100} value={name} disabled={blocked}
          onChange={event => setName(event.target.value)} />
        <label className="form-label mt-2" htmlFor="subtype-active">Classification status</label>
        <select id="subtype-active" className="form-select" value={isActive ? 'active' : 'inactive'} disabled={blocked}
          onChange={event => setIsActive(event.target.value === 'active')}>
          <option value="active">Active</option><option value="inactive">Inactive</option>
        </select>
        <label className="form-label mt-2" htmlFor="subtype-reason">Audit reason</label>
        <textarea id="subtype-reason" className="form-control" rows={2} maxLength={200} value={reason}
          disabled={blocked} onChange={event => setReason(event.target.value)} />
        <button type="button" className="btn btn-primary mt-2" disabled={blocked || !valid}
          onClick={() => void save()}>{saving ? 'Saving…' : 'Save subtype'}</button>
        <p className="mt-2">Parent and code are immutable. Inactive records remain stored; permanent deletion is unavailable.</p>
      </section>
    </div>
  </section>
}
