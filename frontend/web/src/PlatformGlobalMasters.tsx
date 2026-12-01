import { useEffect, useRef, useState, type FormEvent } from 'react'
import { api, post, SessionExpiredError, UncertainWriteError } from './api'
import { ActionButton, useActionFeedback } from './ActionFeedback'

type Kind = 'categories' | 'brands' | 'units'
interface Master { id: number; name: string; isActive: boolean; parentId: number | null; code: string | null; path: string }
interface Page { items: Master[]; nextAfterId: number | null }
const endpoint = (kind: Kind) => '/platform/global-masters/' + kind
function useMasters(kind: Kind, level: number | undefined, term: string, after: number, reload: number, enabled = true, activeOnly = false) {
  const [page, setPage] = useState<Page | null>(null)
  const [error, setError] = useState('')
  useEffect(() => {
    if (!enabled) return
    const controller = new AbortController()
    setPage(null); setError('')
    const params = new URLSearchParams({ search: term, afterId: String(after) })
    if (level) params.set('level', String(level))
    if (activeOnly) params.set('activeOnly', 'true')
    api<Page>(endpoint(kind) + '?' + params, { signal: controller.signal })
      .then(data => { if (!controller.signal.aborted) setPage(data) })
      .catch(cause => { if (!controller.signal.aborted && !(cause instanceof SessionExpiredError))
        setError(cause instanceof Error ? cause.message : 'Unable to load masters.') })
    return () => controller.abort()
  }, [kind, level, term, after, reload, enabled, activeOnly])
  return { page, error }
}
function description(item: Master) { return item.code ? item.code + ' — ' + item.name : item.path }
export function GlobalMasterLookup({ kind, label, level, value, display, onChange, required = false, disabled = false }: {
  kind: Kind; label: string; level?: number; value: number | null | undefined; display: string;
  onChange: (item: Master | null) => void; required?: boolean; disabled?: boolean
}) {
  const [open, setOpen] = useState(false)
  const [search, setSearch] = useState('')
  const [term, setTerm] = useState('')
  const [after, setAfter] = useState(0)
  const { page, error } = useMasters(kind, level, term, after, 0, open && !disabled, true)
  return <div className="position-relative">
    <div className="form-label">{label}{required ? ' *' : ''}</div>
    <div className="d-flex gap-2">
      <button type="button" className="btn btn-outline-secondary flex-grow-1 text-start" disabled={disabled}
        aria-label={'Select ' + label} aria-expanded={open} onClick={() => setOpen(current => !current)}>
        {value ? display || 'Selected #' + value : 'Select ' + label}
      </button>
      {!required && !!value && <button type="button" className="btn btn-outline-secondary" disabled={disabled}
        aria-label={'Clear ' + label} onClick={() => { onChange(null); setOpen(false) }}>Clear</button>}
    </div>
    {open && !disabled && <div className="border rounded p-2 bg-white position-absolute start-0 end-0 shadow" style={{ zIndex: 20 }}>
      <div className="d-flex gap-2 mb-2">
        <input type="search" className="form-control" aria-label={'Search ' + label} value={search}
          onChange={event => setSearch(event.target.value)} onKeyDown={event => {
            if (event.key === 'Enter') { event.preventDefault(); setAfter(0); setTerm(search.trim()) }
          }} />
        <button type="button" className="btn btn-outline-primary" onClick={() => { setAfter(0); setTerm(search.trim()) }}>Search</button>
      </div>
      {error && <p role="alert" className="text-danger">{error}</p>}
      {!page && !error && <p role="status">Loading…</p>}
      {page && <><div className="list-group overflow-auto" style={{ maxHeight: 240 }}>
        {page.items.filter(item => item.isActive).map(item => <button key={item.id} type="button" className="list-group-item list-group-item-action"
          onClick={() => { onChange(item); setOpen(false) }}>{description(item)}</button>)}
      </div>{!page.items.some(item => item.isActive) && <p>No active matches.</p>}
        <div className="d-flex gap-2 mt-2">
          {after > 0 && <button type="button" className="btn btn-sm btn-outline-secondary" onClick={() => setAfter(0)}>First</button>}
          {page.nextAfterId !== null && <button type="button" className="btn btn-sm btn-outline-secondary"
            onClick={() => setAfter(page.nextAfterId ?? 0)}>Next</button>}
          <button type="button" className="btn btn-sm btn-outline-secondary ms-auto" onClick={() => setOpen(false)}>Close</button>
        </div></>}
    </div>}
  </div>
}
const tabs: { label: string; kind: Kind; level?: number }[] = [
  { label: 'Group', kind: 'categories', level: 1 }, { label: 'Subgroup', kind: 'categories', level: 2 },
  { label: 'Category', kind: 'categories', level: 3 }, { label: 'Brand', kind: 'brands' }, { label: 'Unit', kind: 'units' }
]
interface Form { id: number | null; name: string; code: string; isActive: boolean; parentId: number | null; parentLabel: string }
export default function PlatformGlobalMasters({ onBack }: { onBack: () => void }) {
  const { run } = useActionFeedback()
  const [tab, setTab] = useState(0)
  const { label, kind, level } = tabs[tab]
  const [search, setSearch] = useState('')
  const [term, setTerm] = useState('')
  const [after, setAfter] = useState(0)
  const [reload, setReload] = useState(0)
  const [form, setForm] = useState<Form | null>(null)
  const [saving, setSaving] = useState(false)
  const [uncertain, setUncertain] = useState(false)
  const lock = useRef(false)
  const { page, error } = useMasters(kind, level, term, after, reload)
  function open(item?: Master) {
    setUncertain(false)
    setForm(item ? { id: item.id, name: item.name, code: item.code ?? '', isActive: item.isActive,
      parentId: item.parentId, parentLabel: item.path.split(' / ').slice(0, -1).join(' / ') } :
      { id: null, name: '', code: '', isActive: true, parentId: null, parentLabel: '' })
  }
  async function save(event: FormEvent) {
    event.preventDefault()
    if (!form || lock.current || uncertain || (level && level > 1 && !form.parentId)) return
    lock.current = true; setSaving(true)
    try {
      const payload = { name: form.name, code: form.code, parentId: form.parentId, isActive: form.isActive }
      await run('Saving global master…', 'Global master saved.', () => form.id === null
        ? post(endpoint(kind), payload) : api(endpoint(kind) + '/' + form.id, { method: 'PUT', body: JSON.stringify(payload) }))
      setForm(null); setAfter(0); setSearch(''); setTerm(''); setReload(value => value + 1)
    } catch (cause) { if (cause instanceof UncertainWriteError) setUncertain(true) }
    finally { lock.current = false; setSaving(false) }
  }
  return <>
    <div className="page-header"><div><h1>Global Masters</h1></div>
      <button type="button" className="btn btn-outline-secondary" disabled={saving} onClick={onBack}>Global Products</button>
    </div>
    <section className="content-section" aria-label="Global masters">
      <div className="d-flex flex-wrap gap-2 mb-3">{tabs.map((item, index) => <button key={item.label} type="button"
        className={'btn btn-sm ' + (tab === index ? 'btn-primary' : 'btn-outline-secondary')} disabled={saving}
        onClick={() => { setTab(index); setForm(null); setSearch(''); setTerm(''); setAfter(0) }}>{item.label}</button>)}</div>
      {form ? <form onSubmit={event => void save(event)}>
        <h2>{form.id === null ? 'Add' : 'Edit'} {label}</h2>
        <fieldset disabled={saving || uncertain}>
          {level && level > 1 ? <GlobalMasterLookup kind="categories" label={level === 2 ? 'Group' : 'Subgroup'} level={level - 1}
            required value={form.parentId} display={form.parentLabel} disabled={form.id !== null}
            onChange={item => setForm(current => current && ({ ...current, parentId: item?.id ?? null, parentLabel: item?.path ?? '' }))}/> : null}
          <label className="form-label mt-2" htmlFor="global-master-name">Name</label>
          <input id="global-master-name" className="form-control" required minLength={2} maxLength={kind === 'units' ? 60 : 80}
            value={form.name} onChange={event => setForm(current => current && ({ ...current, name: event.target.value }))}/>
          {kind === 'units' && <><label className="form-label mt-2" htmlFor="global-master-code">Unit code</label>
            <input id="global-master-code" className="form-control" required maxLength={12}
              value={form.code} onChange={event => setForm(current => current && ({ ...current, code: event.target.value }))}/></>}
          <label className="form-check mt-3"><input className="form-check-input" type="checkbox" checked={form.isActive}
            onChange={event => setForm(current => current && ({ ...current, isActive: event.target.checked }))}/> Active</label>
        </fieldset>
        {uncertain && <p role="alert" className="alert alert-warning">Save status unknown. Review the list before retrying.</p>}
        <div className="form-footer"><button type="button" className="btn btn-outline-secondary" disabled={saving}
          onClick={() => { setForm(null); setReload(value => value + 1) }}>Cancel / Review</button>
          <ActionButton busy={saving} disabled={uncertain || Boolean(level && level > 1 && !form.parentId)}>Save Master</ActionButton></div>
      </form> : <>
        <form className="d-flex flex-wrap gap-2 mb-3" onSubmit={event => { event.preventDefault(); setAfter(0); setTerm(search.trim()) }}>
          <input type="search" className="form-control w-auto flex-grow-1" placeholder={'Search ' + label.toLowerCase()}
            aria-label={'Search global ' + label.toLowerCase()} value={search} onChange={event => setSearch(event.target.value)}/>
          <button type="submit" className="btn btn-outline-primary">Search</button>
          <button type="button" className="btn btn-primary" onClick={() => open()}>Add {label}</button>
        </form>
        {error && <div role="alert" className="alert alert-danger">{error} <button type="button" className="btn btn-sm btn-outline-secondary"
          onClick={() => setReload(value => value + 1)}>Retry</button></div>}
        {!page && !error && <p role="status">Loading masters…</p>}
        {page && <><div className="table-responsive"><table className="table table-sm align-middle">
          <thead><tr><th>Name</th><th>Status</th><th>Action</th></tr></thead>
          <tbody>{page.items.map(item => <tr key={item.id}><td>{description(item)}</td>
            <td>{item.isActive ? 'Active' : 'Inactive'}</td><td><button type="button" className="btn btn-sm btn-outline-primary" onClick={() => open(item)}>Edit</button></td></tr>)}</tbody>
        </table></div>
        {!page.items.length && <p>No masters found.</p>}
        <div className="d-flex gap-2 justify-content-end">
          <button type="button" className="btn btn-sm btn-outline-secondary" disabled={after === 0} onClick={() => setAfter(0)}>First</button>
          <button type="button" className="btn btn-sm btn-outline-secondary" disabled={page.nextAfterId === null}
            onClick={() => setAfter(page.nextAfterId ?? 0)}>Next</button>
        </div></>}
      </>}
    </section>
  </>
}
