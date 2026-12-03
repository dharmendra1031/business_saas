import { useEffect, useState } from 'react'
import type { DashboardReportScope } from './ownerDashboardData'
import { MasterLookup } from './LookupDialog'
import { api, SessionExpiredError, type RetailDashboard } from './api'
import CashReceipt, { type Receipt } from './CashReceipt'

interface Invoice {
  id: number; locationId: number; locationName?: string | null; customerId?: number | null;
  customerName?: string | null; total: number; currencyCode: string; postedAtUtc: string;
  creditDueDate?: string | null; paymentMethod: 'Cash' | 'Credit' | 'Mixed' | 'UPI'; status: 'Posted' | 'Partial return' | 'Returned'; printAvailable: boolean
  paymentStatus?: 'Paid' | 'Partial' | 'Unpaid'; netSettledAmount?: number; outstanding?: number
}
interface PostedSalesPage {
  items: Invoice[]; total: number; pageSize: number; hasMore: boolean
  totals: { currencyCode: string; total: number; cash: number; credit: number }[]
}
const defaults = { locationId: 0, search: '', fromDate: '', toDate: '', payment: 'All', status: 'All' }

export default function BusinessPostedSales({ dashboard, userId, initialScope }: { dashboard: RetailDashboard; userId: number; initialScope?: DashboardReportScope }) {
  const { business, locations } = dashboard
  const [filters, setFilters] = useState(() => initialScope ? { ...defaults,
    locationId: locations.some(x => x.id === initialScope.locationId) ? initialScope.locationId : 0,
    fromDate: initialScope.date, toDate: initialScope.date } : defaults)
  const [applied, setApplied] = useState(filters)
  const [page, setPage] = useState(1)
  const [reload, setReload] = useState(0)
  const [result, setResult] = useState<PostedSalesPage | null>(null)
  const [error, setError] = useState('')
  const [selected, setSelected] = useState<Invoice | null>(null)
  const [receipt, setReceipt] = useState<Receipt | null>(null)
  const [receiptError, setReceiptError] = useState('')
  const [receiptReload, setReceiptReload] = useState(0)
  const [returnNotice, setReturnNotice] = useState('')
  const invalidDate = !!filters.fromDate && !!filters.toDate && filters.fromDate > filters.toDate
  const base = `/businesses/${business.id}/cash-sales/business-receipts`
  const invoicePdf = (invoice: Invoice) => (invoice.paymentMethod === 'Credit' || !!invoice.creditDueDate)
    ? `/api/businesses/${business.id}/credit-sales/business-invoices/${invoice.id}/pdf?locationId=${invoice.locationId}`
    : `/api${base}/${invoice.id}/pdf?locationId=${invoice.locationId}`
  const change = <K extends keyof typeof defaults>(field: K, value: (typeof defaults)[K]) =>
    setFilters(previous => ({ ...previous, [field]: value }))

  useEffect(() => {
    let active = true
    const controller = new AbortController()
    setResult(null); setError('')
    const query = new URLSearchParams({ locationId: String(applied.locationId), page: String(page),
      search: applied.search, payment: applied.payment, status: applied.status })
    if (applied.fromDate) query.set('fromDate', applied.fromDate)
    if (applied.toDate) query.set('toDate', applied.toDate)
    api<PostedSalesPage>(base + '?' + query, { signal: controller.signal })
      .then(data => { if (active) setResult(data) })
      .catch(cause => {
        if (active && !(cause instanceof SessionExpiredError))
          setError(cause instanceof Error ? cause.message : 'Unable to load invoices.')
      })
    return () => { active = false; controller.abort() }
  }, [base, applied, page, reload])

  useEffect(() => {
    if (!selected) return
    const controller = new AbortController()
    const path = (selected.paymentMethod === 'Credit' || !!selected.creditDueDate)
      ? `/businesses/${business.id}/credit-sales/business-invoices/${selected.id}` : base + '/' + selected.id
    api<Receipt>(path + '?locationId=' + selected.locationId, { signal: controller.signal })
      .then(value => { if (!controller.signal.aborted) setReceipt(value) })
      .catch(cause => {
        if (!controller.signal.aborted && !(cause instanceof SessionExpiredError)) setReceiptError('Unable to open this invoice.')
      })
    return () => controller.abort()
  }, [base, business.id, selected, receiptReload])

  function closeReceipt() {
    setSelected(null); setReceipt(null); setReceiptError(''); setReturnNotice('')
    setReload(value => value + 1)
  }
  function refreshReceipt() {
    setReceipt(null); setReceiptError(''); setReceiptReload(value => value + 1)
  }
  if (receipt && selected) return <CashReceipt receipt={receipt} businessName={business.name}
    pdfPath={invoicePdf(selected)}
    timeZone={business.timeZoneId} backLabel="Back to receipts" onBack={closeReceipt} returnNotice={returnNotice}
    returnEstimate={dashboard.roleCode === 'Owner' ? {
      path: (selected.paymentMethod === 'Credit' || !!selected.creditDueDate)
        ? `/businesses/${business.id}/credit-sales/business-invoices/${receipt.id}` : base + '/' + receipt.id,
      productSearchPath: `/businesses/${business.id}/cash-sales/products`,
      locationId: selected.locationId, userId, canOperate: dashboard.canOperate,
      businessId: business.id, registerRequired: selected.paymentMethod === 'Cash' && dashboard.cashRegisterRequired,
      creditAdjustment: (selected.paymentMethod === 'Credit' || !!selected.creditDueDate),
      onRecorded: (id, total) => {
        setReturnNotice(`Return #${id} recorded: ${receipt.currencyCode} ${total.toFixed(2)}.`)
        refreshReceipt()
      },
      onExchangeRecorded: (id, replacementId) => {
        setReturnNotice(`Exchange recorded: Return #${id}, replacement invoice #${replacementId}.`)
        refreshReceipt()
      }
    } : undefined} />
  if (selected) return <>
    {returnNotice && <p className="alert alert-success" role="status">{returnNotice}</p>}
    {receiptError ? <p className="alert alert-danger" role="alert">{receiptError}{' '}
      <button type="button" className="btn btn-outline-secondary btn-sm" onClick={refreshReceipt}>Retry</button></p> :
      <p role="status">Loading invoice…</p>}
    <button className="btn btn-outline-secondary" type="button" onClick={closeReceipt}>Back to receipts</button>
  </>

  return <>
    <form className="d-flex flex-wrap align-items-end gap-2 mb-3" onSubmit={event => {
      event.preventDefault()
      if (!invalidDate) { setApplied({ ...filters }); setPage(1); setReload(x => x + 1) }
    }}>
      <div><label className="form-label" htmlFor="sales-location">Location</label>
        <MasterLookup id="sales-location" title="Select location" value={filters.locationId} emptyLabel="All locations"
          options={[{ id: 0, name: 'All locations' }, ...locations]} onChange={id => change('locationId', id)} /></div>
      <label>Invoice / customer<input aria-label="Invoice / customer" className="form-control form-control-sm"
        type="search" maxLength={100} placeholder="Number, name or phone" value={filters.search}
        onChange={event => change('search', event.target.value)} /></label>
      <label>From date<input className="form-control form-control-sm" type="date" value={filters.fromDate}
        min="1900-01-01" max="9998-12-31" onChange={event => change('fromDate', event.target.value)} /></label>
      <label>To date<input className="form-control form-control-sm" type="date" value={filters.toDate}
        min="1900-01-01" max="9998-12-31" onChange={event => change('toDate', event.target.value)} /></label>
      <label>Payment<select aria-label="Payment" className="form-select form-select-sm" value={filters.payment}
        onChange={event => change('payment', event.target.value)}>
        <option value="All">All methods</option><option>Cash</option><option>Credit</option>
      </select></label>
      <label>Status<select aria-label="Status" className="form-select form-select-sm" value={filters.status}
        onChange={event => change('status', event.target.value)}>
        <option value="All">All statuses</option><option>Posted</option><option>Partial return</option><option>Returned</option>
      </select></label>
      <button type="submit" className="btn btn-primary btn-sm" disabled={invalidDate}>Search</button>
      <button type="button" className="btn btn-outline-secondary btn-sm"
        onClick={() => { setFilters(defaults); setApplied({ ...defaults }); setPage(1); setReload(x => x + 1) }}>Clear filters</button>
    </form>
    {invalidDate && <p role="alert">From date must not be later than To date.</p>}
    {error ? <div className="alert alert-danger" role="alert">{error}{' '}
      <button type="button" className="btn btn-outline-secondary btn-sm" onClick={() => setReload(x => x + 1)}>Retry</button></div> :
      !result ? <p role="status">Loading invoices…</p> : <>
        {result.totals.length > 0 && <div className="d-flex flex-wrap gap-3 border-bottom pb-2 mb-2" aria-label="Filtered gross sales totals">
          {result.totals.map(total => <div key={total.currencyCode} className="d-flex flex-wrap gap-3">
            <span>Gross sales <strong>{total.currencyCode} {total.total.toFixed(2)}</strong></span>
            <span>Cash sales <strong>{total.currencyCode} {total.cash.toFixed(2)}</strong></span>
            <span>Credit sales <strong>{total.currencyCode} {total.credit.toFixed(2)}</strong></span>
          </div>)}
        </div>}
        {result.items.length === 0 ? <p>No matching invoices.</p> : <div className="table-responsive">
          <table className="table table-sm align-middle">
            <thead><tr>{['Invoice', 'Posted', 'Location', 'Customer', 'Payment', 'Payment status', 'Return status'].map(x => <th scope="col" key={x}>{x}</th>)}
              <th scope="col" className="text-end">Amount</th><th scope="col" className="text-end">Net settled</th><th scope="col" className="text-end">Outstanding</th><th scope="col">Print</th></tr></thead>
            <tbody>{result.items.map(item => <tr key={item.id}>
              <td><button type="button" className="btn btn-link p-0" onClick={() => setSelected(item)}>Receipt #{item.id}</button></td>
              <td>{new Date(item.postedAtUtc).toLocaleString(undefined, { timeZone: business.timeZoneId })}</td>
              <td>{item.locationName || locations.find(x => x.id === item.locationId)?.name || '—'}</td>
              <td>{item.customerName || (item.customerId ? 'Customer #' + item.customerId : 'Walk-in')}</td>
              <td>{item.paymentMethod}</td>
              <td>{item.paymentStatus ?? '—'}</td><td>{item.status}</td>
              <td className="text-end text-nowrap">{item.currencyCode} {item.total.toFixed(2)}</td>
              <td className="text-end text-nowrap">{item.netSettledAmount == null ? '—' : item.netSettledAmount.toFixed(2)}</td>
              <td className="text-end text-nowrap">{item.outstanding == null ? '—' : item.outstanding.toFixed(2)}</td>
              <td>{item.printAvailable && <a className="btn btn-sm btn-outline-secondary" aria-label={'Print receipt ' + item.id}
                  href={invoicePdf(item)} target="_blank" rel="noopener noreferrer">Print</a>}</td>
            </tr>)}</tbody>
          </table>
        </div>}
        {(page > 1 || result.hasMore) && <div className="d-flex flex-wrap gap-2 align-items-center">
          <button type="button" className="btn btn-outline-secondary btn-sm" disabled={page === 1}
            onClick={() => setPage(value => value - 1)}>Previous</button>
          <span>{result.items.length ? `Showing ${(page - 1) * result.pageSize + 1}–${(page - 1) * result.pageSize + result.items.length} of ${result.total}` : `0 shown · ${result.total} matching`}</span>
          <button type="button" className="btn btn-outline-secondary btn-sm" disabled={!result.hasMore}
            onClick={() => setPage(value => value + 1)}>Next</button>
        </div>}
      </>}
  </>
}
