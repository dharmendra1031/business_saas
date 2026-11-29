import { useEffect, useState, type FormEvent } from 'react'
import { api, SessionExpiredError } from './api'

export interface CatalogueItem {
  id: number; name: string; barcode: string | null; brand: string; category: string
  packSize: string; unit: string; revision: number; isActive: boolean; imageUrl?: string | null
}
export interface Template {
  id: number; name: string; isActive: boolean; revision: number; productCount: number
}
export type TemplateDetail = Omit<Template, 'productCount'> & { items: CatalogueItem[] }
interface Page<T> { items: T[]; nextAfterId: number | null }

function useSearchPage<T>(path: string, query: string, refresh: number, enabled: boolean) {
  const [page, setPage] = useState<Page<T> | null>(null)
  const [error, setError] = useState('')
  useEffect(() => {
    if (!enabled) return
    const controller = new AbortController()
    setPage(null); setError('')
    api<Page<T>>(path + '?' + query, { signal: controller.signal })
      .then(value => { if (!controller.signal.aborted) setPage(value) })
      .catch(cause => { if (!controller.signal.aborted && !(cause instanceof SessionExpiredError))
        setError(cause instanceof Error ? cause.message : 'Unable to load records.') })
    return () => controller.abort()
  }, [path, query, refresh, enabled])
  return { page, error }
}

export function TemplateList({ path, onOpen, refresh = 0, disabled = false }: {
  path: string; onOpen: (item: Template) => void; refresh?: number; disabled?: boolean
}) {
  const [search, setSearch] = useState('')
  const [term, setTerm] = useState('')
  const [after, setAfter] = useState(0)
  const [retry, setRetry] = useState(0)
  const { page, error } = useSearchPage<Template>(path, new URLSearchParams({ search: term, afterId: String(after) }).toString(), refresh + retry, true)
  function searchSubmit(event: FormEvent) { event.preventDefault(); setAfter(0); setTerm(search.trim()); setRetry(v => v + 1) }
  return <div>
    <form className="d-flex gap-2 mb-2" onSubmit={searchSubmit}>
      <input type="search" className="form-control" value={search} maxLength={100} disabled={disabled} aria-label="Search starter templates"
        placeholder="Search starter templates" onChange={event => setSearch(event.target.value)} />
      <button type="submit" className="btn btn-outline-secondary" disabled={disabled}>Search</button>
    </form>
    {error && <p role="alert" className="text-danger">{error} <button type="button" className="btn btn-sm btn-outline-secondary"
      disabled={disabled} onClick={() => setRetry(v => v + 1)}>Retry</button></p>}
    {!page && !error && <p role="status">Loading templates…</p>}
    {page && <>
      <div className="list-group mb-2">{page.items.map(item => <button type="button" key={item.id} disabled={disabled}
        className="list-group-item list-group-item-action d-flex justify-content-between flex-wrap gap-2" onClick={() => onOpen(item)}>
        <strong>{item.name}</strong><span>{item.productCount} products{item.isActive ? '' : ' · Inactive'}</span>
      </button>)}</div>
      {!page.items.length && <p>No starter templates found.</p>}
      <div className="d-flex justify-content-end gap-2">
        {after > 0 && <button type="button" className="btn btn-sm btn-outline-secondary" disabled={disabled} onClick={() => setAfter(0)}>First</button>}
        {page.nextAfterId !== null && <button type="button" className="btn btn-sm btn-outline-secondary" disabled={disabled}
          onClick={() => setAfter(page.nextAfterId ?? 0)}>Next templates</button>}
      </div>
    </>}
  </div>
}

export function CatalogueRows({ items, selected, limit, onToggle, onSelect, disabled = false }: {
  items: CatalogueItem[]; selected: ReadonlySet<number>; limit: number;
  onToggle: (item: CatalogueItem) => void; onSelect: (items: CatalogueItem[]) => void; disabled?: boolean
}) {
  const available = items.filter(item => item.isActive && !selected.has(item.id))
  const remaining = Math.max(0, limit - selected.size)
  return <>
    {available.length > 0 && <button type="button" className="btn btn-sm btn-outline-primary mb-2"
      disabled={disabled || remaining === 0} onClick={() => onSelect(available.slice(0, remaining))}>
      Select {Math.min(available.length, remaining)} available products
    </button>}
    <div className="list-group">{items.map(item => <label key={item.id} className="list-group-item d-flex align-items-start gap-2">
      <input type="checkbox" className="form-check-input mt-1" aria-label={'Select ' + item.name}
        checked={selected.has(item.id)} disabled={disabled || (!selected.has(item.id) && (!item.isActive || remaining === 0))}
        onChange={() => onToggle(item)} />
      <span className="flex-grow-1"><strong>{item.name}</strong>
        <small className="d-block">{[item.brand, item.category, item.packSize, item.unit, item.barcode, !item.isActive ? 'Inactive' : ''].filter(Boolean).join(' · ')}</small>
      </span>
    </label>)}</div>
  </>
}

export function CatalogueSearch({ path, selected, limit, onToggle, onSelect, disabled = false, availableOnly = false }: {
  path: string; selected: ReadonlySet<number>; limit: number;
  onToggle: (item: CatalogueItem) => void; onSelect: (items: CatalogueItem[]) => void; disabled?: boolean; availableOnly?: boolean
}) {
  const [search, setSearch] = useState('')
  const [term, setTerm] = useState('')
  const [after, setAfter] = useState(0)
  const [retry, setRetry] = useState(0)
  const params = new URLSearchParams({ afterId: String(after) })
  if (availableOnly) params.set('availableOnly', 'true')
  if (term) params.set(/^(?:[0-9]{8}|[0-9]{12,14})$/.test(term) ? 'barcode' : 'search', term)
  const { page, error } = useSearchPage<CatalogueItem>(path, params.toString(), retry, Boolean(term))
  return <div>
    <form className="d-flex gap-2 mb-2" onSubmit={event => { event.preventDefault(); setAfter(0); setTerm(search.trim()); setRetry(v => v + 1) }}>
      <input type="search" className="form-control" maxLength={150} value={search} disabled={disabled}
        aria-label="Search catalogue products" placeholder="Product name or barcode" onChange={event => setSearch(event.target.value)} />
      <button type="submit" className="btn btn-outline-primary" disabled={disabled || !search.trim()}>Search</button>
    </form>
    {error && term && <p role="alert" className="text-danger">{error}</p>}
    {term && !page && !error && <p role="status">Loading catalogue…</p>}
    {term && page && <>
      <CatalogueRows items={page.items} selected={selected} limit={limit} onToggle={onToggle} onSelect={onSelect} disabled={disabled}/>
      {!page.items.length && <p>No matching products.</p>}
      <div className="d-flex justify-content-end gap-2 mt-2">
        {after > 0 && <button type="button" className="btn btn-sm btn-outline-secondary" disabled={disabled} onClick={() => setAfter(0)}>First</button>}
        {page.nextAfterId !== null && <button type="button" className="btn btn-sm btn-outline-secondary" disabled={disabled}
          onClick={() => setAfter(page.nextAfterId ?? 0)}>Next products</button>}
      </div>
    </>}
  </div>
}
