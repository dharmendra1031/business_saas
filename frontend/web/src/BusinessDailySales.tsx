import { useEffect, useState } from 'react'
import type { DashboardReportScope } from './ownerDashboardData'
import { MasterLookup } from './LookupDialog'
import { api, SessionExpiredError, type RetailDashboard } from './api'

interface Report {
  date: string
  timeZoneId: string
  totals: { currencyCode: string; receiptCount: number; salesTotal: number;
    returnCount: number; refundTotal: number; netSales: number; cashCollected: number; cashRefunded: number; cashSales?: number; cashReturns?: number;
    creditSales?: number; creditReturns?: number; creditCollections?: number;
    upiCollected?: number; upiRefunded?: number; creditAdjusted?: number }[]
}

export default function BusinessDailySales({ dashboard, initialScope }: { dashboard: RetailDashboard; initialScope?: DashboardReportScope }) {
  const { business, locations } = dashboard
  const [locationId, setLocationId] = useState(() => initialScope && (initialScope.locationId === 0 || locations.some(x => x.id === initialScope.locationId)) ? initialScope.locationId : locations[0]?.id ?? 0)
  const [date, setDate] = useState(() => {
    if (initialScope) return initialScope.date
    const parts = new Intl.DateTimeFormat('en', {
      timeZone: business.timeZoneId, year: 'numeric', month: '2-digit', day: '2-digit'
    }).formatToParts(new Date())
    return ['year', 'month', 'day'].map(part => parts.find(x => x.type === part)?.value).join('-')
  })
  const [includeCredit, setIncludeCredit] = useState(!!initialScope)
  const [report, setReport] = useState<Report | null>(null)
  const [error, setError] = useState('')
  const [loading, setLoading] = useState(false)
  const [reload, setReload] = useState(0)

  useEffect(() => {
    if (!locations.length || !date) return
    let active = true
    const controller = new AbortController()
    setReport(null)
    setError('')
    setLoading(true)
    const params = new URLSearchParams({ locationId: String(locationId), date, ...(includeCredit ? { includeCredit: 'true' } : {}) })
    api<Report>(`/businesses/${business.id}/cash-sales/daily-report?${params}`, { signal: controller.signal })
      .then(value => { if (active) setReport(value) })
      .catch(cause => {
        if (active && !(cause instanceof SessionExpiredError)) setError('Unable to load daily sales.')
      }).finally(() => { if (active) setLoading(false) })
    return () => { active = false; controller.abort() }
  }, [business.id, locationId, date, reload, locations.length, includeCredit])

  const showUpi = report?.totals.some(total => (total.upiCollected ?? 0) !== 0 || (total.upiRefunded ?? 0) !== 0)
  const showAdjustment = includeCredit && report?.totals.some(total => (total.creditAdjusted ?? 0) !== 0)

  return <>
    <div className="platform-search mb-3">
      <div><label className="form-label" htmlFor={locations.length > 1 ? 'daily-sales-location' : undefined}>Location</label>
        {locations.length === 1 ? <div className="fw-semibold">{locations[0].name}</div> :
          <MasterLookup id="daily-sales-location" title="Select report location" value={locationId}
            emptyLabel="Select location" options={[{ id: 0, name: 'All locations' }, ...locations]} onChange={setLocationId} />}</div>
      <label>Sales scope<select aria-label="Sales scope" className="form-select" value={includeCredit ? 'all' : 'cash'}
        onChange={event => setIncludeCredit(event.target.value === 'all')}>
        <option value="cash">Cash only</option><option value="all">Cash + Credit</option>
      </select></label>
      <label>Business date<input className="form-control" type="date" value={date}
        min="1900-01-01" max="9998-12-31" onChange={event => setDate(event.target.value)} /></label>
    </div>
    {!locations.length ? <p>No authorized locations.</p> : !date ? <p>Choose a business date.</p> :
      loading ? <p role="status">Loading daily sales…</p> :
      error ? <div role="alert">{error}{' '}<button type="button" className="btn btn-outline-secondary btn-sm"
        onClick={() => setReload(value => value + 1)}>Retry</button></div> :
      report && <>
        <p>{report.date} · {report.timeZoneId} · {locationId === 0 ? 'All locations' : locations.find(x => x.id === locationId)?.name}</p>
        <p className="small">{includeCredit ? 'Sales and returns use their own posting dates. Credit collections count as payments received, not new sales. Cash and UPI are reported separately. Register opening balances and other cash movements are excluded.' : 'Non-credit sales and their returns only, including UPI. Credit sales, credit collections and register opening balances are excluded.'}</p>
        {report.totals.length === 0 ? <p>{includeCredit ? 'No posted sales, returns or collections for this date and location.' : 'No posted cash receipts or returns for this date and location.'}</p> :
          <div className="table-responsive"><table className="table table-sm">
            <thead><tr><th scope="col">Currency</th><th scope="col">Receipts</th><th scope="col">Returns</th>
              <th scope="col" className="text-end">Gross sales value</th>
              <th scope="col" className="text-end">Return value</th>
              <th scope="col" className="text-end">Net sales</th>
              {includeCredit && <><th scope="col" className="text-end">Cash sales</th><th scope="col" className="text-end">Cash returns</th>
                <th scope="col" className="text-end">Credit sales</th><th scope="col" className="text-end">Credit returns</th>
                <th scope="col" className="text-end">Credit collections</th></>}
              <th scope="col" className="text-end">Cash collected</th>
              <th scope="col" className="text-end">Cash refunded</th>
              {showUpi && <><th scope="col" className="text-end">UPI collected</th><th scope="col" className="text-end">UPI refunded</th></>}
              {showAdjustment && <th scope="col" className="text-end">Credit adjusted</th>}</tr></thead>
            <tbody>{report.totals.map(total => <tr key={total.currencyCode}>
              <td>{total.currencyCode}</td><td>{total.receiptCount.toLocaleString()}</td>
              <td>{total.returnCount.toLocaleString()}</td>
              <td className="text-end">{total.salesTotal.toFixed(2)}</td>
              <td className="text-end">{total.refundTotal.toFixed(2)}</td>
              <td className="text-end"><strong>{total.netSales.toFixed(2)}</strong></td>
              {includeCredit && <><td className="text-end">{total.cashSales?.toFixed(2)}</td><td className="text-end">{total.cashReturns?.toFixed(2)}</td>
                <td className="text-end">{total.creditSales?.toFixed(2)}</td><td className="text-end">{total.creditReturns?.toFixed(2)}</td>
                <td className="text-end">{total.creditCollections?.toFixed(2)}</td></>}
              <td className="text-end">{total.cashCollected.toFixed(2)}</td>
              <td className="text-end">{total.cashRefunded.toFixed(2)}</td>
              {showUpi && <><td className="text-end">{(total.upiCollected ?? 0).toFixed(2)}</td>
                <td className="text-end">{(total.upiRefunded ?? 0).toFixed(2)}</td></>}
              {showAdjustment && <td className="text-end">{(total.creditAdjusted ?? 0).toFixed(2)}</td>}
            </tr>)}</tbody>
          </table></div>}
      </>}
  </>
}
