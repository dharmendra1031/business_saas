import { useEffect, useRef, useState, type FormEvent } from 'react'
import { api, post, SessionExpiredError, UncertainWriteError } from './api'
import { ActionButton, useActionFeedback } from './ActionFeedback'
import PlatformGlobalMasters, { GlobalMasterLookup } from './PlatformGlobalMasters'
import PlatformStarterTemplates from './PlatformStarterTemplates'

interface Product {
  id: number
  name: string
  barcode: string | null
  imageUrl?: string | null
  brand: string
  category: string
  packSize: string
  unit: string
  isActive: boolean
  revision: number
  globalCategoryId?: number | null
  globalBrandId?: number | null
  globalUnitId?: number | null
}
interface ProductPage { items: Product[]; nextAfterId: number | null }
type ProductForm = Omit<Product, 'id' | 'barcode' | 'revision' | 'imageUrl'> & { barcode: string; expectedRevision?: number }
const empty: ProductForm = { name: '', barcode: '', brand: '', category: '', packSize: '', unit: '', isActive: true }
const fields = [
  ['name', 'Product name', 150], ['barcode', 'Manufacturer barcode (optional)', 14],
  ['packSize', 'Pack size', 40]
] as const
const path = '/platform/global-products'

export default function PlatformGlobalProducts() {
  const { run } = useActionFeedback()
  const [showMasters, setShowMasters] = useState(false)
  const [showTemplates, setShowTemplates] = useState(false)
  const [search, setSearch] = useState('')
  const [filter, setFilter] = useState({ term: '', afterId: 0 })
  const [history, setHistory] = useState<number[]>([])
  const [result, setResult] = useState<ProductPage | null>(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [reload, setReload] = useState(0)
  const [editing, setEditing] = useState<number | null>(null)
  const [form, setForm] = useState<ProductForm | null>(null)
  const [saving, setSaving] = useState(false)
  const [uncertain, setUncertain] = useState(false)
  const writeLock = useRef(false)

  useEffect(() => {
    if (showMasters || showTemplates) return
    const controller = new AbortController()
    setLoading(true)
    setError('')
    setResult(null)
    const params = new URLSearchParams({ afterId: String(filter.afterId) })
    if (filter.term) {
      if (/^(?:[0-9]{8}|[0-9]{12,14})$/.test(filter.term)) params.set('barcode', filter.term)
      else params.set('search', filter.term)
    }
    api<ProductPage>(path + '?' + params, { signal: controller.signal })
      .then(value => { if (!controller.signal.aborted) setResult(value) })
      .catch(cause => {
        if (!controller.signal.aborted && !(cause instanceof SessionExpiredError))
          setError(cause instanceof Error ? cause.message : 'Unable to load products.')
      })
      .finally(() => { if (!controller.signal.aborted) setLoading(false) })
    return () => controller.abort()
  }, [filter, reload, showMasters, showTemplates])

  function applySearch(event: FormEvent) {
    event.preventDefault()
    setHistory([])
    setFilter({ term: search.trim(), afterId: 0 })
  }

  function open(product?: Product) {
    setEditing(product?.id ?? null)
    setForm(product ? { name: product.name, barcode: product.barcode ?? '', brand: product.brand,
      category: product.category, packSize: product.packSize, unit: product.unit, isActive: product.isActive, expectedRevision: product.revision,
      globalCategoryId: product.globalCategoryId, globalBrandId: product.globalBrandId, globalUnitId: product.globalUnitId } : { ...empty })
    setUncertain(false)
  }

  async function save(event: FormEvent) {
    event.preventDefault()
    if (!form || !form.globalUnitId || !form.globalCategoryId || writeLock.current || uncertain) return
    writeLock.current = true
    setSaving(true)
    try {
      await run('Saving global product…', 'Global product saved.', () => editing === null
        ? post(path, form) : api(path + '/' + editing, { method: 'PUT', body: JSON.stringify(form) }))
      setForm(null)
      setHistory([])
      setFilter({ term: '', afterId: 0 })
      setSearch('')
    } catch (cause) {
      if (cause instanceof UncertainWriteError) setUncertain(true)
    } finally {
      writeLock.current = false
      setSaving(false)
    }
  }

  if (showTemplates) return <PlatformStarterTemplates onBack={() => setShowTemplates(false)}/>
  if (showMasters) return <PlatformGlobalMasters onBack={() => setShowMasters(false)}/>
  return <>
    <div className="page-header"><div><h1>Global Products</h1></div>
      {!form && <div className="d-flex flex-wrap gap-2">
        <button type="button" className="btn btn-outline-secondary" onClick={() => setShowMasters(true)}>Global Masters</button>
        <button type="button" className="btn btn-outline-secondary" onClick={() => setShowTemplates(true)}>Starter Templates</button>
        <button type="button" className="btn btn-primary" onClick={() => open()}>Add Product</button>
      </div>}
    </div>
    <section className="content-section" aria-label="Global catalogue">
      {form ? <form onSubmit={event => void save(event)}>
        <h2>{editing === null ? 'New global product' : 'Edit global product'}</h2>
        <fieldset disabled={saving || uncertain}>
          <div className="row g-2">
            {fields.map(([field, label, max]) => <div className="col-12 col-md-6" key={field}>
              <label className="form-label" htmlFor={'global-' + field}>{label}</label>
              <input id={'global-' + field} className="form-control" maxLength={max}
                required={field === 'name'} value={form[field]}
                readOnly={editing !== null && (field === 'barcode' || field === 'packSize')}
                onChange={event => setForm(current => current && ({ ...current, [field]: event.target.value }))} />
            </div>)}
            <div className="col-12 col-md-6"><GlobalMasterLookup kind="categories" label="Classification" required
              value={form.globalCategoryId} display={form.category}
              onChange={item => setForm(current => current && ({ ...current, globalCategoryId: item?.id ?? null, category: item?.name ?? '' }))}/></div>
            <div className="col-12 col-md-6"><GlobalMasterLookup kind="brands" label="Brand" value={form.globalBrandId} display={form.brand}
              onChange={item => setForm(current => current && ({ ...current, globalBrandId: item?.id ?? null, brand: item?.name ?? '' }))}/></div>
            <div className="col-12 col-md-6"><GlobalMasterLookup kind="units" label="Stock unit" required
              value={form.globalUnitId} display={form.unit} disabled={editing !== null && !!form.globalUnitId}
              onChange={item => setForm(current => current && ({ ...current, globalUnitId: item?.id ?? null, unit: item?.code ?? '' }))}/></div>
          </div>
          {editing !== null && <p className="form-hint mt-2">Barcode, pack size and unit cannot be changed in an existing product.</p>}
          <label className="form-check mt-3"><input className="form-check-input" type="checkbox" checked={form.isActive}
            onChange={event => setForm(current => current && ({ ...current, isActive: event.target.checked }))} /> Active</label>
        </fieldset>
        {uncertain && <p className="alert alert-warning" role="alert">Save status unknown. Return to the catalogue and check before trying again.</p>}
        <div className="form-footer">
          <button type="button" className="btn btn-outline-secondary" disabled={saving}
            onClick={() => { setForm(null); setReload(value => value + 1) }}>{uncertain ? 'Review catalogue' : 'Cancel'}</button>
          <ActionButton busy={saving} disabled={uncertain || !form.globalCategoryId || !form.globalUnitId}>Save Product</ActionButton>
        </div>
      </form> : <>
        <form className="d-flex flex-wrap gap-2 mb-3" onSubmit={applySearch}>
          <input type="search" className="form-control w-auto flex-grow-1" aria-label="Search global products"
            placeholder="Product name or barcode" maxLength={150} value={search} onChange={event => setSearch(event.target.value)} />
          <button type="submit" className="btn btn-outline-primary">Search</button>
        </form>
        {loading && <p role="status">Loading products…</p>}
        {error && <div className="alert alert-danger" role="alert">{error}{' '}
          <button type="button" className="btn btn-sm btn-outline-secondary" onClick={() => setReload(value => value + 1)}>Retry</button></div>}
        {result && <><div className="table-responsive"><table className="table table-sm align-middle">
          <thead><tr><th>Product</th><th>Barcode</th><th>Brand</th><th>Pack / Unit</th><th>Status</th><th>Action</th></tr></thead>
          <tbody>{result.items.map(product => <tr key={product.id}>
            <td>{product.imageUrl && <a href={product.imageUrl} target="_blank" rel="noreferrer"
              aria-label={`Open photo of ${product.name}`} className="float-start me-2">
              <img src={product.imageUrl} alt="" width={48} height={48} loading="lazy" referrerPolicy="no-referrer"
                className="object-fit-contain rounded border bg-white" />
            </a>}{product.name}<small className="d-block">{product.category}</small></td>
            <td>{product.barcode ?? '—'}</td><td>{product.brand || '—'}</td>
            <td>{[product.packSize, product.unit].filter(Boolean).join(' / ')}</td>
            <td>{product.isActive ? 'Active' : 'Inactive'}</td>
            <td><button type="button" className="btn btn-sm btn-outline-primary" onClick={() => open(product)}>Edit</button></td>
          </tr>)}</tbody>
        </table></div>
        {result.items.length === 0 && <p>No products found.</p>}
        <div className="d-flex gap-2 justify-content-end">
          <button type="button" className="btn btn-sm btn-outline-secondary" disabled={!history.length} onClick={() => {
            setFilter(current => ({ ...current, afterId: history[history.length - 1] ?? 0 }))
            setHistory(current => current.slice(0, -1))
          }}>Previous</button>
          <button type="button" className="btn btn-sm btn-outline-secondary" disabled={result.nextAfterId === null} onClick={() => {
            setHistory(current => [...current, filter.afterId])
            setFilter(current => ({ ...current, afterId: result.nextAfterId ?? 0 }))
          }}>Next</button>
        </div></>}
      </>}
    </section>
  </>
}
