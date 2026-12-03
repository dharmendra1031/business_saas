import { useCallback, useEffect, useRef, useState } from 'react'
import { api, type RetailDashboard } from './api'
import { ReturnEstimate, type Receipt, type ReturnOptions } from './CashReceipt'

interface Invoice {
  id: number; locationId: number; customerName?: string | null; customerPhone?: string | null;
  total: number; currencyCode: string; postedAtUtc: string; creditDueDate?: string | null;
  paymentMethod: string; paymentStatus?: string; status: string
}
interface InvoicePage { items: Invoice[]; hasMore: boolean }
interface Target { id: number; locationId: number; credit: boolean }
export function readPosReturnTarget(key: string): { target: Target | null; error: string } {
  try {
    const raw = sessionStorage.getItem(key)
    if (raw === null) return { target: null, error: '' }
    const target = JSON.parse(raw) as Target
    if (!Number.isSafeInteger(target.id) || target.id <= 0 || !Number.isSafeInteger(target.locationId) ||
      target.locationId <= 0 || typeof target.credit !== 'boolean') throw new Error('Invalid saved return')
    return { target, error: '' }
  } catch { return { target: null, error: 'Return recovery storage is unavailable. Verify earlier refunds before continuing.' } }
}
export default function PosReturnCart({ dashboard, userId, locationId, storageKey, onBlocked }: {
  dashboard: RetailDashboard; userId: number; locationId: number; storageKey: string; onBlocked: (blocked: boolean) => void
}) {
  const { business } = dashboard
  const base = '/businesses/' + business.id + '/cash-sales'
  const [saved] = useState(() => readPosReturnTarget(storageKey))
  const [target, setTarget] = useState(saved.target)
  const [receipt, setReceipt] = useState<Receipt | null>(null)
  const [query, setQuery] = useState('')
  const [applied, setApplied] = useState('')
  const [page, setPage] = useState(1)
  const [reload, setReload] = useState(0)
  const [result, setResult] = useState<InvoicePage | null>(null)
  const [loading, setLoading] = useState(false)
  const [receiptLoading, setReceiptLoading] = useState(!!saved.target)
  const [receiptReload, setReceiptReload] = useState(0)
  const [locked, setLocked] = useState(!!saved.target)
  const [searchError, setSearchError] = useState('')
  const [receiptError, setReceiptError] = useState('')
  const [notice, setNotice] = useState('')
  const [version, setVersion] = useState(0)
  const selecting = useRef(false)
  const path = target ? (target.credit ? '/businesses/' + business.id + '/credit-sales/business-invoices/' : base + '/business-receipts/') + target.id : ''
  const blocked = locked || receiptLoading || !!receiptError || !!saved.error
  useEffect(() => { onBlocked(blocked) }, [blocked, onBlocked])
  const updateLock = useCallback((value: boolean) => { setLocked(value); if (value) onBlocked(true) }, [onBlocked])
  useEffect(() => {
    if (!applied || !locationId) return
    const controller = new AbortController()
    setLoading(true); setResult(null); setSearchError('')
    const params = new URLSearchParams({ locationId: String(locationId), payment: 'All', status: 'All', page: String(page), search: applied })
    api<InvoicePage>(base + '/business-receipts?' + params, { signal: controller.signal }).then(value => {
      if (!controller.signal.aborted) setResult(value)
    }).catch(cause => {
      if (!controller.signal.aborted) setSearchError(cause instanceof Error ? cause.message : 'Invoice search failed.')
    }).finally(() => { if (!controller.signal.aborted) setLoading(false) })
    return () => controller.abort()
  }, [base, locationId, applied, page, reload])
  useEffect(() => {
    if (!target) return
    const controller = new AbortController()
    setReceiptLoading(true); setReceipt(null); setReceiptError('')
    api<Receipt>(path + '?locationId=' + target.locationId, { signal: controller.signal }).then(value => {
      if (controller.signal.aborted) return
      if (value.id !== target.id || value.locationId !== target.locationId || value.businessId !== business.id ||
        !!value.creditDueDate !== target.credit || !Array.isArray(value.lines) || !value.lines.length)
        throw new Error('Invoice identity could not be verified.')
      setReceipt(value)
      if (value.exchange) setLocked(false)
      // The mounted shared return component decides whether a persisted refund is unresolved.
    }).catch(cause => {
      if (!controller.signal.aborted) setReceiptError(cause instanceof Error ? cause.message : 'Invoice could not be loaded.')
    }).finally(() => { if (!controller.signal.aborted) { selecting.current = false; setReceiptLoading(false) } })
    return () => controller.abort()
  }, [target, path, business.id, receiptReload])
  function select(invoice: Invoice) {
    if (blocked || selecting.current || invoice.locationId !== locationId) return
    const next = { id: invoice.id, locationId: invoice.locationId, credit: !!invoice.creditDueDate }
    try { sessionStorage.setItem(storageKey, JSON.stringify(next)) }
    catch { setSearchError('Unable to save the invoice recovery reference. Return not started.'); return }
    selecting.current = true; onBlocked(true); setLocked(true); setReceiptLoading(true)
    setReceipt(null); setNotice(''); setTarget(next); setVersion(v => v + 1)
  }
  function clearTarget() {
    // Only clear a failed *load* when no financial request for this invoice exists.
    if (!target || !receiptError) return
    try {
      const prefix = userId + ':' + target.locationId + ':' + path
      if (sessionStorage.getItem('cash-return:' + prefix) !== null || sessionStorage.getItem('cash-exchange:' + prefix) !== null) {
        setReceiptError('A saved transaction requires recovery. Retry loading the original invoice.'); return
      }
      sessionStorage.removeItem(storageKey)
      setTarget(null); setReceiptError(''); setLocked(false); selecting.current = false
    } catch { setReceiptError('Recovery storage cannot be verified.') }
  }
  const money = (amount: number, currency: string) => currency + ' ' + amount.toFixed(2)
  const options: ReturnOptions | null = target ? { path, productSearchPath: base + '/products',
    locationId: target.locationId, userId, businessId: business.id,
    canOperate: dashboard.canOperate && dashboard.roleCode === 'Owner',
    registerRequired: dashboard.cashRegisterRequired, creditAdjustment: target.credit,
    onRecorded: (id, total) => {
      setNotice('Return #' + id + ' recorded: ' + money(total, receipt?.currencyCode ?? business.currencyCode))
      setLocked(true); onBlocked(true); setReceipt(null); setReceiptReload(n => n + 1); setVersion(v => v + 1); setReload(n => n + 1)
    }, onExchangeRecorded: () => {} } : null
  return <div className="pos-grid">
    <section className="content-section pos-catalog" aria-label="Original invoice search">
      <div className="pos-panel-heading"><h2>Search Original Invoice</h2></div>
      <form className="pos-search" onSubmit={event => {
        event.preventDefault()
        if (blocked || !query.trim()) return
        const term = query.trim().replace(/^INV-(?=\d+$)/i, '')
        setApplied(term); setPage(1); setReload(n => n + 1)
      }}>
        <input className="form-control" type="search" aria-label="Invoice number, mobile or customer name"
          placeholder="Invoice No. / Mobile / Customer Name" maxLength={100} value={query}
          disabled={blocked} onFocus={event => event.currentTarget.select()} onChange={event => setQuery(event.target.value)} />
        <button type="submit" className="btn btn-outline-primary" disabled={blocked || loading || !query.trim()}>Search</button>
      </form>
      <div className="pos-return-invoices">
        {searchError && <p role="alert" className="text-danger">{searchError}</p>}
        {saved.error && <p role="alert" className="text-danger">{saved.error}</p>}
        {loading ? <p role="status">Searching invoices…</p> : result ? result.items.length ? <>
          <div className="table-responsive"><table className="table table-sm align-middle">
            <thead><tr><th>Invoice</th><th>Customer</th><th>Date</th><th>Total</th><th>Status</th></tr></thead>
            <tbody>{result.items.map(item => <tr key={item.id} aria-selected={item.id === target?.id}>
              <td><button type="button" className="btn btn-link p-0" disabled={blocked || item.id === target?.id}
                onClick={() => select(item)}>#{item.id}</button></td>
              <td>{item.customerName || 'Walk-in'}{item.customerPhone && <small className="d-block">{item.customerPhone}</small>}</td>
              <td>{new Date(item.postedAtUtc).toLocaleDateString(undefined, { timeZone: business.timeZoneId })}</td>
              <td className="text-nowrap">{money(item.total, item.currencyCode)}</td>
              <td>{item.paymentMethod} · {item.paymentStatus ?? '—'}<small className="d-block">{item.status}</small></td>
            </tr>)}</tbody>
          </table></div>
          <div className="d-flex gap-2 align-items-center">
            <button type="button" className="btn btn-outline-secondary btn-sm" disabled={blocked || page === 1} onClick={() => setPage(n => n - 1)}>Previous</button>
            <span>Page {page}</span>
            <button type="button" className="btn btn-outline-secondary btn-sm" disabled={blocked || !result.hasMore} onClick={() => setPage(n => n + 1)}>Next</button>
          </div>
        </> : <p>No matching invoices at this location.</p> : <p>Enter an invoice number, mobile number or customer name.</p>}
        {receipt && <div className="border rounded p-2 mt-3">
          <strong>Invoice #{receipt.id}</strong> · {receipt.customerName || 'Walk-in'}<br />
          {receipt.paymentMethod} · {receipt.paymentStatus ?? '—'} · {money(receipt.total, receipt.currencyCode)}
          {receipt.outstanding != null && <p className="mb-0">Outstanding: {money(receipt.outstanding, receipt.currencyCode)}</p>}
        </div>}
      </div>
    </section>
    <section className="content-section pos-basket" aria-label="Return cart">
      <div className="pos-panel-heading"><h2>Return Cart</h2>{receipt && <span className="pos-count-pill">#{receipt.id}</span>}</div>
      {notice && <p className="alert alert-success m-2" role="status">{notice}</p>}
      {receiptLoading ? <p className="p-2" role="status">Loading original invoice…</p> : receiptError ? <div className="p-2" role="alert">
        <p>{receiptError}</p><button type="button" className="btn btn-outline-primary btn-sm me-2" onClick={() => setReceiptReload(n => n + 1)}>Retry invoice</button>
        <button type="button" className="btn btn-outline-secondary btn-sm" onClick={clearTarget}>Clear selection</button>
      </div> : receipt && options ? receipt.exchange ? <p className="p-2">Replacement invoice returns require reconciliation.</p> :
        <ReturnEstimate key={path + ':' + version} receipt={receipt} options={options} pos onBlocked={updateLock} /> :
        <div className="pos-basket-empty"><strong>Select an original invoice</strong><p>Its posted products will appear here with return quantities initially zero.</p></div>}
    </section>
  </div>
}
