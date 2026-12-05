import { useEffect, useRef, useState, type FormEvent } from 'react'
import { MasterLookup } from './LookupDialog'
import { api, post, SessionExpiredError } from './api'
import RetailStockAdjustments from './RetailStockAdjustments'
import RetailStockTransfers from './RetailStockTransfers'
import QuickOpeningStock from './QuickOpeningStock'
import { openingValueCents, displayOpeningValue } from './stockQuantity'
import { Boxes, MapPin, Search } from 'lucide-react'

interface Location {
  id: number
  name: string
  code: string
}

interface StockItem {
  id: number
  name: string
  sku: string
  unitCode?: string | null
  isActive: boolean
  quantity: number
  hasStockRecord: boolean
  inventoryValue?: number | null
  reorderLevel: number | null
}

interface StockPage {
  items: StockItem[]
  total: number
  page: number
  pageSize: number
}

interface StockMovement {
  id: number
  productId: number
  name: string
  sku: string
  unitCode?: string | null
  quantityChange: number
  balanceAfter: number
  openingUnitCost?: number | null
  movementValue?: number | null
  sourceType: string
  sourceId: number
  reason: string | null
  postedAtUtc: string
  actor: string | null
}

interface MovementPage {
  items: StockMovement[]
  total: number
  page: number
  pageSize: number
}

interface Reconciliation {
  status: 'Matched' | 'Mismatch' | 'NotInitialized'
  recordedQuantity: number | null
  ledgerQuantity: number
  latestBalance: number | null
  difference: number
  movementCount: number
  valueStatus?: 'Matched' | 'Mismatch' | 'Unknown' | 'Unverified' | 'NotInitialized'
  recordedValue?: number | null
  ledgerValue?: number | null
  valueDifference?: number | null
}

function StockReconciliation({ path }: { path: string }) {
  const [result, setResult] = useState<Reconciliation | null>(null)
  const [request, setRequest] = useState(0)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  useEffect(() => {
    if (!request) return
    const controller = new AbortController()
    setBusy(true)
    setResult(null)
    setError('')
    api<Reconciliation>(path, { signal: controller.signal })
      .then(value => { if (!controller.signal.aborted) setResult(value) })
      .catch(cause => { if (!controller.signal.aborted && !(cause instanceof SessionExpiredError)) setError(message(cause)) })
      .finally(() => { if (!controller.signal.aborted) setBusy(false) })
    return () => controller.abort()
  }, [path, request])
  return <div className="border rounded p-2 mb-3">
    <div className="d-flex flex-wrap gap-2 align-items-center justify-content-between">
      <strong>Stock reconciliation</strong>
      <button type="button" className="btn btn-sm btn-outline-secondary" disabled={busy}
        onClick={() => setRequest(value => value + 1)}>{busy ? 'Checking…' : 'Check stock balance'}</button>
    </div>
    {error && <p className="text-danger small mb-0 mt-2" role="alert">{error}</p>}
    {result && <div role="status" className="mt-2">
      <strong className={result.status === 'Mismatch' ? 'text-danger' : ''}>
        {result.status === 'Matched' ? 'Balance matches ledger totals' :
          result.status === 'Mismatch' ? 'Stock difference requires review' : 'Stock not initialized'}
      </strong>
      <div className="row g-2 small mt-1">
        <div className="col-6">Recorded: {result.recordedQuantity?.toFixed(3) ?? '—'}</div>
        <div className="col-6">Ledger total: {result.ledgerQuantity.toFixed(3)}</div>
        <div className="col-6">Last posted balance: {result.latestBalance?.toFixed(3) ?? '—'}</div>
        <div className="col-6">Difference: {result.difference.toFixed(3)}</div>
      </div>
      {result.valueStatus && <div className="border-top mt-2 pt-2">
        <strong className={result.valueStatus === 'Mismatch' ? 'text-danger' : ''}>
          {result.valueStatus === 'Matched' ? 'Stock value matches ledger' :
            result.valueStatus === 'Mismatch' ? 'Stock value difference requires review' :
            result.valueStatus === 'Unknown' ? 'Stock valuation cannot be verified: historical cost unknown' :
            result.valueStatus === 'Unverified' ? 'Resolve quantity difference before verifying value' : 'Stock value not initialized'}
        </strong>
        <div className="row g-2 small mt-1">
          <div className="col-6">Recorded value: {result.recordedValue?.toFixed(2) ?? 'Unknown'}</div>
          <div className="col-6">Ledger value: {result.ledgerValue?.toFixed(2) ?? 'Unknown'}</div>
          <div className="col-6">Value difference: {result.valueDifference?.toFixed(2) ?? '—'}</div>
        </div>
      </div>}
      <p className="small mb-0 mt-1">{result.movementCount} movements checked for totals. No stock is changed.</p>
    </div>}
  </div>
}

function message(error: unknown): string {
  return error instanceof Error ? error.message : 'Request failed. Please try again.'
}

export default function RetailStock({ businessId, locations, canOperate, isOwner, initialAlertLocationId, userId }: {
  userId: number
  businessId: number
  locations: Location[]
  canOperate: boolean
  isOwner: boolean
  initialAlertLocationId: number | null
}) {
  const selectedLocation = locations.find(x => x.id === initialAlertLocationId)?.id ?? locations[0]?.id ?? 0
  const [locationId, setLocationId] = useState(selectedLocation)
  const [alertsOnly, setAlertsOnly] = useState(initialAlertLocationId !== null)
  const [items, setItems] = useState<StockItem[]>([])
  const [total, setTotal] = useState(0)
  const [page, setPage] = useState(1)
  const [search, setSearch] = useState('')
  const [query, setQuery] = useState('')
  const [loading, setLoading] = useState(false)
  const [error, setError] = useState('')
  const [reload, setReload] = useState(0)
  const [opening, setOpening] = useState<StockItem | null>(null)
  const [quickOpening, setQuickOpening] = useState(false)
  const [adjusting, setAdjusting] = useState<StockItem | null>(null)
  const [adjustmentsOpen, setAdjustmentsOpen] = useState(false)
  const [transfersOpen, setTransfersOpen] = useState(false)
  const [transferSource, setTransferSource] = useState<number | undefined>()
  const [quantity, setQuantity] = useState('')
  const [openingCost, setOpeningCost] = useState('')
  const openingValue = openingValueCents(quantity.trim(), openingCost.trim())
  const [saving, setSaving] = useState(false)
  const [saveError, setSaveError] = useState('')
  const [notice, setNotice] = useState('')
  const [historyProductId, setHistoryProductId] = useState<number | null>(null)
  const [historyPage, setHistoryPage] = useState(1)
  const [history, setHistory] = useState<StockMovement[]>([])
  const [historyTotal, setHistoryTotal] = useState(0)
  const [historyLoading, setHistoryLoading] = useState(false)
  const [historyError, setHistoryError] = useState('')
  const quantityInput = useRef<HTMLInputElement>(null)

  const basePath = `/businesses/${businessId}/stock/locations/${locationId}`

  useEffect(() => {
    setPage(1)
    setSearch('')
    setQuery('')
    setOpening(null)
    setQuickOpening(false)
    setAdjusting(null)
    setAdjustmentsOpen(false)
    setHistoryProductId(null)
    setNotice('')
  }, [locationId])

  useEffect(() => {
    if (!locationId) return
    const controller = new AbortController()
    let active = true
    setLoading(true)
    setError('')
    setItems([])
    setTotal(0)
    api<StockPage>(basePath + '?' + new URLSearchParams({
      page: String(page), search: query, ...(alertsOnly ? { alertsOnly: 'true' } : {})
    }), { signal: controller.signal })
      .then(data => {
        if (!active) return
        setItems(data.items)
        setTotal(data.total)
      })
      .catch(cause => {
        if (active && !(cause instanceof SessionExpiredError)) setError(message(cause))
      })
      .finally(() => { if (active) setLoading(false) })
    return () => { active = false; controller.abort() }
  }, [basePath, page, query, alertsOnly, reload])

  useEffect(() => {
    if (!historyProductId) return
    const controller = new AbortController()
    let active = true
    setHistoryLoading(true)
    setHistoryError('')
    setHistory([])
    setHistoryTotal(0)
    const params = new URLSearchParams({
      productId: String(historyProductId), page: String(historyPage)
    })
    api<MovementPage>(basePath + '/movements?' + params, { signal: controller.signal })
      .then(data => {
        if (!active) return
        setHistory(data.items)
        setHistoryTotal(data.total)
      })
      .catch(cause => {
        if (active && !(cause instanceof SessionExpiredError)) setHistoryError(message(cause))
      })
      .finally(() => { if (active) setHistoryLoading(false) })
    return () => { active = false; controller.abort() }
  }, [basePath, historyProductId, historyPage, reload])

  useEffect(() => {
    if (opening) quantityInput.current?.focus()
  }, [opening])

  function chooseOpening(item: StockItem) {
    setOpening(item)
    setAdjusting(null)
    setQuantity('')
    setOpeningCost('')
    setSaveError('')
    setNotice('')
  }

  async function postOpening(event: FormEvent) {
    event.preventDefault()
    if (!opening || !canOperate || saving || !quantity.trim()) return
    const amount = Number(quantity)
    if (!Number.isFinite(amount) || amount < 0 || amount > 9999999999.999 ||
      Math.round(amount * 1000) / 1000 !== amount) {
      setSaveError('Enter a non-negative quantity with up to three decimal places.')
      return
    }
    if (openingCost.trim() && openingValue === null) {
      setSaveError('Enter a valid non-negative purchase cost with up to two decimals. Maximum opening value is 9999999999.99.')
      return
    }
    const costWarning = amount > 0 && !openingCost.trim()
      ? ' Purchase cost is not entered; stock value and profit may remain unknown.' : ''
    if (!window.confirm(`Post opening stock of ${quantity} for ${opening.name}? This can only be done once.${costWarning}`))
      return

    setSaving(true)
    setSaveError('')
    setNotice('')
    try {
      await post(basePath + '/opening', { productId: opening.id, quantity: amount,
        ...(openingCost.trim() ? { openingUnitCost: Number(openingCost) } : {}) })
      setNotice(`Opening stock posted for ${opening.name}.`)
      setOpening(null)
      setReload(value => value + 1)
    } catch (cause) {
      if (!(cause instanceof SessionExpiredError)) setSaveError(message(cause))
    } finally {
      setSaving(false)
    }
  }

  if (locations.length === 0)
    return <section className="content-section retail-masters">
      <h2>Stock</h2><p>No assigned business location is available.</p>
    </section>

  if (transfersOpen) return <section className="content-section retail-masters business-module-card" aria-label="Stock transfer">
    <div className="masters-heading business-module-heading"><h2>Inventory</h2></div>
    <div className="d-flex gap-2 mb-3" role="group" aria-label="Inventory sections">
      <button type="button" className="btn btn-sm btn-outline-secondary" onClick={() => { setTransfersOpen(false); setTransferSource(undefined); setReload(value => value + 1) }}>Stock</button>
      <button type="button" className="btn btn-sm btn-primary" aria-pressed="true">Stock Transfer</button>
    </div>
    <RetailStockTransfers key={businessId + ':' + userId} businessId={businessId} userId={userId} canOperate={canOperate} initialSource={transferSource} suggestedSource={isOwner ? locationId : undefined} />
  </section>

  return (
    <section className="content-section retail-masters business-module-card retail-stock-list" aria-label="Retail stock">
      <div className="masters-heading business-module-heading">
        <h2>Inventory</h2>
        <div className="business-location-picker">
          {locations.length === 1
            ? <span className="business-location-name"><MapPin size={16} aria-hidden="true" /> {locations[0].name}</span>
            : <>
              <label className="form-label" htmlFor="stock-location"><MapPin size={16} /> Stock location</label>
              <MasterLookup id="stock-location" title="Select stock location" value={locationId}
                emptyLabel="Select location" options={locations}
                disabled={saving || opening !== null || adjustmentsOpen} onChange={setLocationId} />
            </>}
        </div>
      </div>

      <div className="d-flex gap-2 mb-3" role="group" aria-label="Inventory sections">
        <button type="button" className="btn btn-sm btn-primary" aria-pressed="true">Stock</button>
        <button type="button" className="btn btn-sm btn-outline-secondary" disabled={saving || !!opening || adjustmentsOpen}
          onClick={() => setTransfersOpen(true)}>Stock Transfer</button>
      </div>
      {!canOperate && <div className="alert alert-warning" role="status">
        Your subscription is inactive. Stock is read-only.
      </div>}
      {error && <div className="alert alert-danger" role="alert">
        {error} <button type="button" className="btn btn-sm btn-outline-secondary ms-2"
          onClick={() => setReload(value => value + 1)}>Retry</button>
      </div>}
      {notice && <div className="alert alert-success" role="status">{notice}</div>}
      {quickOpening && canOperate && <QuickOpeningStock key={basePath} path={basePath}
        locationName={locations.find(x => x.id === locationId)?.name ?? ''}
        onClose={() => { setQuickOpening(false); setReload(v => v + 1) }}
        onPosted={() => setReload(v => v + 1)}
        onTransfer={isOwner && locations.length > 1 ? () => { setQuickOpening(false); setTransferSource(locationId); setTransfersOpen(true) } : undefined}/>}

      {opening && canOperate && <form className="product-form" onSubmit={event => void postOpening(event)}>
        <h3>Opening stock — {opening.name}</h3>
        <p className="field-help">
          Opening stock can only be posted once.
        </p>
        {saveError && <div className="alert alert-danger" role="alert">{saveError}</div>}
        <div className="form-grid">
          <div>
            <label className="form-label" htmlFor="stock-opening-quantity">Opening quantity *</label>
            <input ref={quantityInput} id="stock-opening-quantity" className="form-control"
              type="number" min="0" max="9999999999.999" step="0.001" required
              value={quantity} disabled={saving} onChange={event => setQuantity(event.target.value)} />
          </div>
          <div>
            <label className="form-label" htmlFor="stock-opening-cost">Unit purchase cost {opening.unitCode ? '/ ' + opening.unitCode : ''}</label>
            <input id="stock-opening-cost" className="form-control" type="number" min="0" max="9999999999.99"
              step="0.01" value={openingCost} disabled={saving} onChange={event => setOpeningCost(event.target.value)} />
            <small className="field-help">Optional if cost is unknown. Enter actual opening purchase cost, not selling price.</small>
          </div>
        </div>
        <p className="mt-2">Opening value: <strong>{openingValue === null ? (Number(quantity) === 0 && quantity.trim() ? '0.00' : 'Cost unknown') : displayOpeningValue(openingValue)}</strong></p>
        <div className="form-footer">
          <button type="button" className="btn btn-outline-secondary"
            disabled={saving} onClick={() => { setOpening(null); setSaveError('') }}>Cancel</button>
          <button type="submit" className="btn btn-primary" disabled={saving}>
            {saving ? 'Posting…' : 'Post opening stock'}
          </button>
        </div>
      </form>}

      {!opening && !adjustmentsOpen && historyProductId === null && <>
      <div className="d-flex flex-wrap justify-content-end gap-2 px-3 mt-2">
        {isOwner && canOperate && locations.length > 1 && <button type="button" className="btn btn-primary btn-sm"
          onClick={() => { setTransferSource(locationId); setTransfersOpen(true) }}>Transfer stock</button>}
        {canOperate && <button type="button" className="btn btn-outline-primary btn-sm" onClick={() => setQuickOpening(true)}>Quick Opening Stock</button>}
        <button type="button" className="btn btn-outline-secondary btn-sm" onClick={() => { setAdjusting(null); setAdjustmentsOpen(true) }}>Stock adjustments</button></div>
      <form className="masters-search business-stock-search" onSubmit={event => {
        event.preventDefault()
        setPage(1)
        setQuery(search.trim())
      }}>
        <label htmlFor="stock-search" className="visually-hidden">Search stock products</label>
        <Search size={18} className="business-filter-icon" aria-hidden="true" />
        <input id="stock-search" className="form-control" type="search" maxLength={100}
          placeholder="Product name, SKU or barcode" value={search}
          onChange={event => setSearch(event.target.value)} />
        <button type="submit" className="btn btn-outline-secondary">Search</button>
      </form>
      <label className="business-inventory-alert-filter">
        <input type="checkbox" checked={alertsOnly} onChange={event => {
          setAlertsOnly(event.target.checked)
          setPage(1)
        }} />
        Alerts only <small>{!loading && !error ? `${total} at this location` : 'At selected location'}</small>
      </label>

      {loading ? <div role="status" className="business-module-loading">Loading inventory…</div>
        : error ? null
          : items.length === 0 ? <div className="business-empty-state" role="status">
            <Boxes size={28} /><strong>{alertsOnly ? (query ? 'No matching stock alerts' : 'No stock alerts at this location') :
              query ? 'No matching products' : 'No products in this inventory'}</strong>
            <p>{alertsOnly
              ? (query ? 'Try clearing the search or choosing another location.'
                : 'Only initialized stock at or below a configured reorder level appears here.')
              : query ? 'Try a different product name or SKU.' :
                'Add actual products in your catalog, then return to record opening quantities.'}</p>
          </div>
            : <div className="table-responsive">
              <table className="table table-sm align-middle business-record-table">
                <thead><tr><th scope="col">Product</th><th scope="col" className="stock-sku-col">SKU</th>
                  <th scope="col" className="text-end">Available stock</th>
                  <th scope="col" className="text-end">Actions</th></tr></thead>
                <tbody>{items.map(item => <tr key={item.id}>
                  <td><strong>{item.name}</strong><small className="stock-mobile-sku">{item.sku}</small>
                    {!item.isActive && <small className="product-secondary">Inactive</small>}</td>
                  <td className="stock-sku-col">{item.sku}</td>
                  <td className="text-end">
                    {item.hasStockRecord
                      ? <>
                        <strong className={item.quantity > 0 ? 'text-success' : ''}>
                          {item.quantity.toFixed(3)}{item.unitCode ? ` ${item.unitCode}` : ''}
                        </strong>
                        <small className="product-secondary">Stock value: {item.inventoryValue == null ? 'Cost unknown' : item.inventoryValue.toFixed(2)}</small>
                        {alertsOnly && item.reorderLevel !== null && <small className="business-stock-threshold">
                          {item.quantity === 0 ? 'Out of stock' : 'Low stock'}
                          {' · '}Reorder at {item.reorderLevel}{item.unitCode ? ` ${item.unitCode}` : ''}
                        </small>}
                      </>
                      : <span className="business-record-status is-inactive">Not initialized</span>}
                  </td>
                  <td className="text-end text-nowrap">
                    {canOperate && item.isActive && !item.hasStockRecord &&
                      <button type="button" className="btn btn-sm btn-outline-secondary me-2"
                        onClick={() => chooseOpening(item)}>Set opening</button>}
                    {canOperate && item.isActive && item.hasStockRecord &&
                      <button type="button" className="btn btn-sm btn-outline-secondary me-2"
                        onClick={() => { setAdjusting(item); setAdjustmentsOpen(true); setOpening(null) }}>Adjust</button>}
                    {item.hasStockRecord &&
                      <button type="button" className="btn btn-sm btn-outline-secondary"
                        onClick={() => {
                          setHistoryProductId(item.id)
                          setHistoryPage(1)
                        }}>History</button>}
                  </td>
                </tr>)}</tbody>
              </table>
            </div>}

      {!loading && !error && (total > 20 || page > 1) && <div className="masters-pages">
        <span className="small text-secondary">Page {page} · {total} {alertsOnly ? 'alerts' : 'products'} at this location</span>
        <div className="btn-group">
          <button type="button" className="btn btn-sm btn-outline-secondary" disabled={page === 1}
            onClick={() => setPage(current => current - 1)}>Previous</button>
          <button type="button" className="btn btn-sm btn-outline-secondary" disabled={page * 20 >= total}
            onClick={() => setPage(current => current + 1)}>Next</button>
        </div>
      </div>}

      </>}
      {adjustmentsOpen && <RetailStockAdjustments key={locationId}
        businessId={businessId} locationId={locationId} canOperate={canOperate} isOwner={isOwner}
        selected={adjusting} onCancel={() => setAdjusting(null)}
         onClose={() => { setAdjusting(null); setAdjustmentsOpen(false) }}
        onPosted={() => setReload(value => value + 1)} />}

      {historyProductId !== null && <div className="product-form">
        <div className="masters-heading">
          <h3>Stock movement history</h3>
          <button type="button" className="btn btn-sm btn-outline-secondary"
            onClick={() => setHistoryProductId(null)}>Back to inventory</button>
        </div>
        <StockReconciliation key={basePath + '/' + historyProductId + '/' + reload}
          path={basePath + '/reconciliation/' + historyProductId} />
        {historyError && <div className="alert alert-danger" role="alert">{historyError}</div>}
        {historyLoading ? <p role="status">Loading movements…</p>
          : historyError ? null
            : history.length === 0 ? <p>No stock movements found.</p>
              : <div className="table-responsive">
                <table className="table table-sm align-middle">
                  <thead><tr><th scope="col">Date / time (local)</th><th scope="col">Source</th>
                    <th scope="col" className="text-end">Change</th>
                    <th scope="col" className="text-end">Balance after</th>
                    <th scope="col">Posted by</th></tr></thead>
                  <tbody>{history.map(entry => <tr key={entry.id}>
                    <td>{new Date(entry.postedAtUtc + (entry.postedAtUtc.endsWith('Z') ? '' : 'Z')).toLocaleString()}</td>
                    <td>
                      {entry.sourceType === 'Receiving' ? 'Goods received' :
                        entry.sourceType === 'CashSaleLine' || entry.sourceType === 'CashSale' ? 'Cash sale' :
                          entry.sourceType === 'TransferDispatch' ? 'Stock transfer out' :
                            entry.sourceType === 'TransferReceive' ? 'Stock transfer in' :
                              entry.sourceType === 'TransferReturn' ? 'Stock returned to source' :
                              entry.sourceType === 'Opening' ? 'Opening stock' : entry.sourceType}
                      {entry.sourceId > 0 && <small className="product-secondary">
                        {entry.sourceType === 'Receiving' || entry.sourceType === 'CashSaleLine'
                          ? `Source line #${entry.sourceId}` : `Source #${entry.sourceId}`}
                      </small>}
                      {entry.reason && <small className="product-secondary">{entry.reason}</small>}
                      {entry.sourceType === 'Opening' && <small className="product-secondary">
                        Opening unit cost: {entry.openingUnitCost == null ? 'Not recorded' : entry.openingUnitCost.toFixed(2)}
                      </small>}
                    </td>
                    <td className="text-end">{entry.quantityChange.toFixed(3)}<small className="d-block text-secondary">Value: {entry.movementValue == null ? 'Unknown' : entry.movementValue.toFixed(2)}</small></td>
                    <td className="text-end">{entry.balanceAfter.toFixed(3)}</td>
                    <td>{entry.actor ?? '—'}</td>
                  </tr>)}</tbody>
                </table>
              </div>}
        {!historyLoading && !historyError && (historyPage > 1 || historyTotal > 20) && <div className="masters-pages">
          <span className="small text-secondary">Page {historyPage} · {historyTotal} movements</span>
          <div className="btn-group">
            <button type="button" className="btn btn-sm btn-outline-secondary" disabled={historyPage === 1}
              onClick={() => setHistoryPage(current => current - 1)}>Previous</button>
            <button type="button" className="btn btn-sm btn-outline-secondary"
              disabled={historyPage * 20 >= historyTotal}
              onClick={() => setHistoryPage(current => current + 1)}>Next</button>
          </div>
        </div>}
      </div>}
    </section>
  )
}
