import { useEffect, useLayoutEffect, useRef, useState } from 'react'
import { api, post, UncertainWriteError, ApiResponseError } from './api'

interface Product { id: number; name: string; sku: string; unitCode?: string | null }
interface Page { items: Product[]; total: number; pageSize: number }
interface Row { product: Product; quantity: string; cost: string }
interface Result { created: number; retained: number; totalOpeningValue: number }
const limit = 50
function scaled(value: string, digits: number): bigint | null {
  if (!/^\d+(?:\.\d+)?$/.test(value)) return null
  const [whole, fraction = ''] = value.split('.')
  if (fraction.length > digits || whole.length > 10) return null
  return BigInt(whole + fraction.padEnd(digits, '0'))
}
function valueCents(row: Row): bigint | null {
  const q = scaled(row.quantity, 3), c = scaled(row.cost, 2)
  if (q === null || c === null || q > 9999999999999n || c > 999999999999n) return null
  const value = (q * c + 500n) / 1000n
  return value <= 999999999999n ? value : null
}
function display(value: bigint) {
  return (value / 100n).toString() + '.' + (value % 100n).toString().padStart(2, '0')
}
export default function QuickOpeningStock({ path, locationName, onClose, onPosted, onTransfer }: {
  path: string; locationName: string; onClose: () => void; onPosted: () => void; onTransfer?: () => void
}) {
  const dialog = useRef<HTMLDialogElement>(null)
  const lock = useRef(false)
  const [search, setSearch] = useState('')
  const [term, setTerm] = useState('')
  const [page, setPage] = useState(1)
  const [data, setData] = useState<Page | null>(null)
  const [rows, setRows] = useState<Row[]>([])
  const [busy, setBusy] = useState(false)
  const [uncertain, setUncertain] = useState(false)
  const [error, setError] = useState('')
  const [loadError, setLoadError] = useState('')
  const [problemId, setProblemId] = useState<number>()
  const [result, setResult] = useState<Result | null>(null)
  const [refresh, setRefresh] = useState(0)
  useLayoutEffect(() => { const el = dialog.current; el?.showModal(); return () => el?.close() }, [])
  useEffect(() => {
    const ctrl = new AbortController()
    setData(null); setLoadError('')
    api<Page>(path + '?' + new URLSearchParams({ openingOnly: 'true', search: term, page: String(page) }), { signal: ctrl.signal })
      .then(value => { if (!ctrl.signal.aborted) setData(value) })
      .catch(cause => { if (!ctrl.signal.aborted) setLoadError(cause instanceof Error ? cause.message : 'Unable to load products.') })
    return () => ctrl.abort()
  }, [path, page, term, refresh])
  const valid = rows.length > 0 && rows.every(row => valueCents(row) !== null)
  const total = rows.reduce((sum, row) => sum + (valueCents(row) ?? 0n), 0n)
  function toggle(product: Product) {
    setRows(current => current.some(row => row.product.id === product.id) ? current.filter(row => row.product.id !== product.id) :
      current.length < limit ? [...current, { product, quantity: '', cost: '' }] : current)
  }
  function close() {
    if (lock.current) return
    if (rows.length && !window.confirm('Discard the remaining opening stock selection? Review stock if the last save status is unknown.')) return
    onClose()
  }
  async function save() {
    if (lock.current || !valid) return
    if (!uncertain && !window.confirm('Post opening stock at ' + locationName + '? Opening stock is recorded only once.')) return
    lock.current = true; setBusy(true); setError(''); setResult(null); setProblemId(undefined)
    try {
      const response = await post<Result>(path + '/opening/bulk', {
        items: rows.map(row => ({ productId: row.product.id, quantity: Number(row.quantity), openingUnitCost: Number(row.cost) }))
      })
      setResult(response); setRows([]); setUncertain(false); setPage(1); setRefresh(v => v + 1); onPosted()
    } catch (cause) {
      if (cause instanceof UncertainWriteError) setUncertain(true)
      if (cause instanceof ApiResponseError) { setUncertain(false); setProblemId(cause.productId) }
      setError(cause instanceof Error ? cause.message : 'Unable to post opening stock.')
    } finally { lock.current = false; setBusy(false) }
  }
  return <dialog ref={dialog} className="entry-dialog" aria-label="Quick opening stock"
    style={{ width: 'min(960px, calc(100% - 24px))', maxWidth: 'calc(100% - 24px)' }}
    onCancel={event => { event.preventDefault(); close() }}>
    <div className="d-flex align-items-center justify-content-between gap-2 mb-2">
      <h3 className="h5 mb-0">Quick opening stock — {locationName}</h3>
      <button type="button" className="btn btn-sm btn-outline-secondary" onClick={close} disabled={busy}>Close</button>
    </div>
    <p className="small">Select up to 50 uninitialized products. Enter quantities and purchase cost per stock unit in the business currency. This records historical opening value, not current inventory valuation.</p>
    {result && <p role="status" className="alert alert-success">{result.created} posted; {result.retained} previously posted; opening value {result.totalOpeningValue.toFixed(2)}.</p>}
    {error && <p role="alert" className="alert alert-danger">{error}</p>}
    {uncertain && <p className="alert alert-warning">Save status unknown. Retry the same selection without changing its quantities or costs.</p>}
    <div className="row g-3">
      <div className="col-12 col-lg-5">
        <form className="d-flex gap-2 mb-2" onSubmit={event => { event.preventDefault(); setPage(1); setTerm(search.trim()); setRefresh(v => v + 1) }}>
          <input className="form-control" aria-label="Search uninitialized products" value={search} maxLength={100}
            disabled={busy || uncertain} onChange={event => setSearch(event.target.value)}/>
          <button type="submit" className="btn btn-outline-secondary" disabled={busy || uncertain}>Search</button>
        </form>
        {loadError && <p role="alert" className="text-danger">{loadError}</p>}
        {!data && !loadError && <p role="status">Loading products…</p>}
        {data && <>
          {!data.items.length && <p>No uninitialized products found.</p>}
          <div className="list-group">{data.items.map(product => {
            const selected = rows.some(row => row.product.id === product.id)
            return <label key={product.id} className="list-group-item d-flex gap-2">
              <input type="checkbox" className="form-check-input" checked={selected}
                aria-label={'Select opening ' + product.name} disabled={busy || uncertain || (!selected && rows.length >= limit)} onChange={() => toggle(product)}/>
              <span>{product.name}<small className="d-block">{product.sku} · {product.unitCode}</small></span>
            </label>
          })}</div>
          <div className="d-flex justify-content-end gap-2 mt-2">
            <button type="button" className="btn btn-sm btn-outline-secondary" disabled={busy || uncertain || page === 1} onClick={() => setPage(v => v - 1)}>Previous</button>
            <button type="button" className="btn btn-sm btn-outline-secondary" disabled={busy || uncertain || page * data.pageSize >= data.total} onClick={() => setPage(v => v + 1)}>Next</button>
          </div>
        </>}
      </div>
      <div className="col-12 col-lg-7">
        <strong>Selected ({rows.length}/{limit})</strong>
        <div className="list-group mt-2">{rows.map(row => <div key={row.product.id} className={'list-group-item' + (problemId === row.product.id ? ' border-danger' : '')}>
          <div className="d-flex justify-content-between gap-2"><strong>{row.product.name} · {row.product.unitCode}</strong>
            <button type="button" className="btn btn-sm btn-outline-secondary" disabled={busy || uncertain} onClick={() => toggle(row.product)}>Remove</button></div>
          <div className="row g-2 mt-1">
            {(['quantity', 'cost'] as const).map(field => <div key={field} className="col-6">
              <label className="form-label small" htmlFor={'opening-' + field + '-' + row.product.id}>{field === 'quantity' ? 'Quantity' : 'Unit purchase cost'}</label>
              <input id={'opening-' + field + '-' + row.product.id} aria-label={field + ' for ' + row.product.name}
                className="form-control form-control-sm" inputMode="decimal" value={row[field]} disabled={busy || uncertain} maxLength={15}
                onChange={event => setRows(current => current.map(item => item.product.id === row.product.id ? { ...item, [field]: event.target.value } : item))}/>
            </div>)}
          </div>
          <small>Opening value: {valueCents(row) === null ? '—' : display(valueCents(row)!)}</small>
        </div>)}</div>
        <p className="mt-2"><strong>Total opening value: {valid ? display(total) : '—'}</strong></p>
      </div>
    </div>
    <div className="form-footer">{result && onTransfer && !rows.length && !busy && !uncertain &&
      <button type="button" className="btn btn-outline-primary" onClick={onTransfer}>Transfer to Other Location</button>}<button type="button" className="btn btn-primary" disabled={busy || !valid}
      onClick={() => void save()}>{busy ? 'Posting…' : uncertain ? 'Retry same opening batch' : 'Post opening batch'}</button></div>
  </dialog>
}
