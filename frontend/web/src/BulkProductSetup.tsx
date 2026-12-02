import { useLayoutEffect, useRef, useState } from 'react'
import { api, post, ApiResponseError, UncertainWriteError } from './api'
import { ActionButton } from './ActionFeedback'
import BarcodeImport from './BarcodeImport'
import { moneyCents } from './posMoney'
import { CatalogueRows, CatalogueSearch, TemplateList, type CatalogueItem, type Template, type TemplateDetail } from './StarterCatalogue'

const limit = 5000
const batchSize = 50
const pageSize = 50
type Row = { product: CatalogueItem; price: string }
interface Result { items: { globalProductId: number; id: number; salePrice: number; created: boolean }[]; created: number; retained: number }
function validPrice(value: string) {
  return value === '' || (/^\d+(?:\.\d{1,2})?$/.test(value) && moneyCents(value) >= 0 && moneyCents(value) <= 999999999999)
}
export default function BulkProductSetup({ businessId, currencyCode, onClose, onChanged }: {
  businessId: number; currencyCode: string; onClose: () => void; onChanged: () => void
}) {
  const dialog = useRef<HTMLDialogElement>(null)
  const lock = useRef(false)
  const [mode, setMode] = useState<'templates' | 'search' | 'barcode'>('templates')
  const [template, setTemplate] = useState<TemplateDetail | null>(null)
  const [templateFilter, setTemplateFilter] = useState('')
  const [rows, setRows] = useState<Row[]>([])
  const [rowPage, setRowPage] = useState(0)
  const [progress, setProgress] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [problemId, setProblemId] = useState<number | undefined>()
  const [result, setResult] = useState<Result | null>(null)
  const [uncertain, setUncertain] = useState(false)
  const [refresh, setRefresh] = useState(0)
  useLayoutEffect(() => {
    const element = dialog.current
    element?.showModal()
    return () => element?.close()
  }, [])
  const base = '/businesses/' + businessId
  const selected = new Set(rows.map(row => row.product.id))
  function add(items: CatalogueItem[]) {
    setRows(current => {
      const ids = new Set(current.map(x => x.product.id))
      return [...current, ...items.filter(item => item.isActive && !ids.has(item.id))
        .map(product => ({ product, price: '' }))].slice(0, limit)
    })
  }
  function toggle(item: CatalogueItem) {
    setRows(current => current.some(x => x.product.id === item.id) ? current.filter(x => x.product.id !== item.id) :
      item.isActive && current.length < limit ? [...current, { product: item, price: '' }] : current)
  }
  async function open(item: Template) {
    if (lock.current) return
    lock.current = true; setBusy(true); setError('')
    try {
      setTemplate(await api<TemplateDetail>(base + '/starter-templates/' + item.id))
      setTemplateFilter('')
    } catch (cause) { setError(cause instanceof Error ? cause.message : 'Unable to load template.') }
    finally { lock.current = false; setBusy(false) }
  }
  async function save() {
    if (lock.current || !rows.length || rows.some(row => !validPrice(row.price))) return
    lock.current = true; setBusy(true); setError(''); setProblemId(undefined); setResult(null)
    let created = 0, retained = 0
    const total = rows.length
    try {
      // Each confirmed chunk is removed from the queue. A failed/uncertain chunk and
      // all unattempted rows remain for explicit retry; no stock or price overwrite.
      for (let offset = 0; offset < total; offset += batchSize) {
        setProgress('Saving ' + (offset + 1) + '–' + Math.min(offset + batchSize, total) + ' of ' + total)
        const batch = rows.slice(offset, offset + batchSize)
        const saved = await post<Result>(base + '/global-products/bulk-adopt', {
          items: batch.map(row => ({ globalProductId: row.product.id, expectedRevision: row.product.revision, salePrice: Number(row.price) }))
        })
        const savedIds = new Set(saved.items.map(item => item.globalProductId))
        if (savedIds.size !== batch.length || batch.some(row => !savedIds.has(row.product.id)))
          throw new UncertainWriteError('Incomplete batch response. Retry the remaining selection safely.')
        created += saved.created; retained += saved.retained
        setTemplate(current => current && ({ ...current, items: current.items.filter(item => !savedIds.has(item.id)) }))
        setRows(current => current.filter(row => !savedIds.has(row.product.id)))
        setRowPage(0)
        setResult({ items: [], created, retained })
      }
      setUncertain(false)
    } catch (cause) {
      if (cause instanceof UncertainWriteError) setUncertain(true)
      if (cause instanceof ApiResponseError) { setProblemId(cause.productId); setUncertain(false) }
      setError(cause instanceof Error ? cause.message : 'Unable to save products.')
    } finally {
      setProgress(''); setRefresh(v => v + 1); onChanged()
      lock.current = false; setBusy(false)
    }
  }
  function close() {
    if (lock.current) return
    if (rows.length && !window.confirm('Discard the remaining selected products? Confirmed batches are already saved.')) return
    if (uncertain) onChanged()
    onClose()
  }
  const currentPage = Math.min(rowPage, Math.max(0, Math.ceil(rows.length / pageSize) - 1))
  const visible = template?.items.filter(item => [item.name, item.brand, item.category, item.barcode ?? ''].join(' ').toLowerCase().includes(templateFilter.trim().toLowerCase())) ?? []
  return <dialog ref={dialog} aria-label="Quick product setup" className="entry-dialog"
    style={{ width: 'min(960px, calc(100% - 24px))', maxWidth: 'calc(100% - 24px)' }}
    onCancel={event => { event.preventDefault(); close() }}>
    <div className="d-flex justify-content-between align-items-center gap-2 mb-3">
      <h3 className="h5 mb-0">Quick product setup</h3>
      <button type="button" className="btn btn-sm btn-outline-secondary" disabled={busy} onClick={close}>Close</button>
    </div>
    {progress && <p role="status">{progress}</p>}
    {result && <div className="alert alert-success" role="status">{result.created} products added; {result.retained} existing products retained with their original prices.</div>}
    {error && <p role="alert" className="alert alert-danger">{error}</p>}
    {uncertain && <p className="alert alert-warning">Save status unknown for the last chunk. Retry the remaining selection safely; existing products and prices will be retained.</p>}
    <p className="small">Up to 5,000 selections. Saving uses independent 50-product transactions; confirmed chunks remain saved if a later chunk fails.</p>
    <div className="row g-3">
      <div className="col-12 col-lg-6">
        <div className="d-flex flex-wrap gap-2 mb-3">
          <button type="button" className={'btn btn-sm ' + (mode === 'templates' ? 'btn-primary' : 'btn-outline-secondary')}
            disabled={busy || uncertain} onClick={() => setMode('templates')}>Starter Templates</button>
          <button type="button" className={'btn btn-sm ' + (mode === 'search' ? 'btn-primary' : 'btn-outline-secondary')}
            disabled={busy || uncertain} onClick={() => setMode('search')}>Search Catalogue</button>
          <button type="button" className={'btn btn-sm ' + (mode === 'barcode' ? 'btn-primary' : 'btn-outline-secondary')}
            disabled={busy || uncertain} onClick={() => setMode('barcode')}>Barcode / CSV</button>
        </div>
        {mode === 'templates' ? template ? <>
          <div className="d-flex justify-content-between align-items-center gap-2 mb-2"><strong>{template.name}</strong>
            <button type="button" className="btn btn-sm btn-outline-secondary" disabled={busy || uncertain} onClick={() => setTemplate(null)}>Back</button>
          </div>
          <input type="search" className="form-control mb-2" placeholder="Filter template products" aria-label="Filter template products"
            disabled={busy || uncertain} value={templateFilter} onChange={event => setTemplateFilter(event.target.value)} />
          <div className="overflow-auto" style={{ maxHeight: 430 }}><CatalogueRows items={visible} selected={selected} limit={limit}
            onToggle={toggle} onSelect={add} disabled={busy || uncertain}/></div>
          {!visible.length && <p>No matching products left to add.</p>}
        </> : <TemplateList path={base + '/starter-templates'} refresh={refresh} onOpen={item => void open(item)} disabled={busy || uncertain}/> :
          mode === 'barcode' ? <BarcodeImport key={refresh} base={base} selected={selected} remaining={limit - rows.length}
            disabled={busy || uncertain} onAdd={items => setRows(current => {
              const ids = new Set(current.map(x => x.product.id))
              return [...current, ...items.filter(row => !ids.has(row.product.id))].slice(0, limit)
            })}/> :
          <CatalogueSearch key={refresh} path={base + '/global-products'} availableOnly selected={selected} limit={limit} onToggle={toggle} onSelect={add} disabled={busy || uncertain}/>}
      </div>
      <div className="col-12 col-lg-6">
        <div className="d-flex align-items-center justify-content-between gap-2 mb-2"><strong>Selected products ({rows.length}/{limit})</strong>
          <button type="button" className="btn btn-sm btn-outline-secondary" disabled={!rows.length || busy || uncertain}
            onClick={() => setRows([])}>Clear</button></div>
        <p className="small">Selling prices ({currencyCode}) are optional. Set a positive price before billing. Stock and existing prices do not change.</p>
        <div className="list-group">{rows.slice(currentPage * pageSize, (currentPage + 1) * pageSize).map(row => <div key={row.product.id} className={'list-group-item' + (problemId === row.product.id ? ' border-danger' : '')}>
          <div className="d-flex justify-content-between align-items-center gap-2">
            <strong>{row.product.name}</strong>
            <button type="button" className="btn btn-sm btn-outline-secondary" disabled={busy || uncertain}
              aria-label={'Remove ' + row.product.name} onClick={() => toggle(row.product)}>Remove</button>
          </div>
          <label className="form-label small mb-1" htmlFor={'bulk-price-' + row.product.id}>Selling price</label>
          <input type="number" inputMode="decimal" min="0" max="9999999999.99" step="0.01" className="form-control form-control-sm"
            id={'bulk-price-' + row.product.id} aria-label={'Selling price for ' + row.product.name}
            value={row.price} disabled={busy || uncertain} onChange={event => {
              // Snapshot the input before React runs the queued state updater.
              const price = event.currentTarget.value
              setRows(current => current.map(x => x.product.id === row.product.id ? { ...x, price } : x))
            }}/>
        </div>)}</div>
        {rows.length > pageSize && <div className="d-flex align-items-center justify-content-between gap-2 mt-2">
          <button type="button" className="btn btn-sm btn-outline-secondary" disabled={busy || currentPage === 0} onClick={() => setRowPage(currentPage - 1)}>Previous selected</button>
          <span className="small">{currentPage + 1} / {Math.ceil(rows.length / pageSize)}</span>
          <button type="button" className="btn btn-sm btn-outline-secondary" disabled={busy || (currentPage + 1) * pageSize >= rows.length} onClick={() => setRowPage(currentPage + 1)}>Next selected</button>
        </div>}
        {!rows.length && <p>Select products to start.</p>}
      </div>
    </div>
    <div className="form-footer mt-3"><ActionButton busy={busy} disabled={!rows.length || rows.some(row => !validPrice(row.price))}
      onClick={() => void save()}>{uncertain ? 'Retry same batch' : 'Add selected products'}</ActionButton></div>
  </dialog>
}
