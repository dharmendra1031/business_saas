import { useEffect, useState, type ReactNode } from 'react'
import { ArrowRight, Banknote, CreditCard, Receipt, RotateCcw, ShoppingCart, TrendingUp, Wallet } from 'lucide-react'
import { api, SessionExpiredError, type RetailDashboard } from './api'
import { useLocalization } from './Localization'
import { businessDate, reportPaths, validateDaily, validateOutstanding, validateInvoices, type DailyReport, type OutstandingReport, type InvoiceReport } from './ownerDashboardData'

type Read<T> = { status: 'loading' } | { status: 'error' } | { status: 'ready'; data: T }
function useReport<T>(path: string, dashboard: RetailDashboard, enabled: boolean, parse: (value: T) => T) {
  const [retry, setRetry] = useState(0)
  const [result, setResult] = useState<{ path: string; dashboard: RetailDashboard; retry: number; read: Read<T> } | null>(null)
  useEffect(() => {
    if (!enabled) return
    const controller = new AbortController()
    const save = (read: Read<T>) => { if (!controller.signal.aborted) setResult({path,dashboard,retry,read}) }
    // Skip React StrictMode's discarded initial effect before sending the request.
    void Promise.resolve().then(async () => {
      if (controller.signal.aborted) return
      try { save({status:'ready', data:parse(await api<T>(path,{signal:controller.signal}))}) }
      catch (cause) { if (!(cause instanceof SessionExpiredError)) save({status:'error'}) }
    })
    return () => controller.abort()
  }, [path,dashboard,enabled,retry])
  const read: Read<T> = enabled && result?.path === path && result.dashboard === dashboard && result.retry === retry ? result.read : {status:'loading'}
  return {read,retry:()=>setRetry(n=>n+1)}
}
export function useOwnerReports(dashboard: RetailDashboard) {
  const enabled = dashboard.roleCode === 'Owner' && dashboard.hasProducts && dashboard.locations.length > 0
  const [date, setDate] = useState(() => businessDate(dashboard.business.timeZoneId))
  const [selectedLocation, setLocation] = useState(0)
  const location = dashboard.locations.some(x=>x.id===selectedLocation) ? selectedLocation : 0
  const paths = reportPaths(dashboard.business.id,location,date)
  const sales = useReport<DailyReport>(paths.sales,dashboard,enabled && !!date,x=>validateDaily(x,date,dashboard.business.timeZoneId))
  const invoices = useReport<InvoiceReport>(paths.invoices,dashboard,enabled && !!date,x=>validateInvoices(x,dashboard.locations.map(l=>l.id),location,date,dashboard.business.timeZoneId))
  const outstanding = useReport<OutstandingReport>(paths.outstanding,dashboard,enabled,x=>validateOutstanding(x,dashboard.business.timeZoneId))
  return { enabled,date,setDate,location,setLocation,sales,invoices,outstanding }
}
type Reports = ReturnType<typeof useOwnerReports>
type T = ReturnType<typeof useLocalization>['t']
function ReadState<TValue>({resource,t}: {resource:{read:Read<TValue>;retry:()=>void};t:T}) {
  return resource.read.status==='loading' ? <p role="status" className="owner-report-message">{t('ownerDash.loading')}</p> : resource.read.status==='error' ?
    <div role="alert" className="owner-report-message">{t('ownerDash.unavailable')} <button type="button" className="btn btn-sm btn-outline-secondary" onClick={resource.retry}>{t('ownerDash.retry')}</button></div> : null
}
function Card({name,icon,value,id,currency,tone='indigo'}:{name:string;icon:ReactNode;value:string;id:string;currency?:string;tone?:string}) {
  return <div className={'owner-finance-card tone-'+tone} data-metric={id} data-currency={currency}>
    <span className="owner-kpi-icon" aria-hidden="true">{icon}</span><small>{name}</small><strong>{value}</strong>
  </div>
}
export function OwnerSalesSummary({dashboard,reports,onReport,onStartBilling}:{dashboard:RetailDashboard;reports:Reports;onReport:()=>void;onStartBilling?:()=>void}) {
  const {t,locale}=useLocalization()
  const {sales,date,setDate,location,setLocation}=reports
  const currency=dashboard.business.currencyCode
  const money=(value:number,code:string)=>new Intl.NumberFormat(locale,{style:'currency',currency:code}).format(value)
  const rows=sales.read.status==='ready' ? sales.read.data.totals : null
  const displayRows=rows && (rows.length ? rows : [{currencyCode:currency,receiptCount:0,salesTotal:0,refundTotal:0,netSales:0,cashSales:0,creditSales:0,creditCollections:0}])
  return <section className="content-section owner-report-panel" aria-label={t('ownerDash.sales')}>
    <div className="owner-report-heading">
      <h2>{t('ownerDash.sales')}</h2>
      <div className="owner-report-heading-actions">
        <button type="button" className="business-setup-alert-link" onClick={onReport}>{t('ownerDash.openReport')} <ArrowRight size={15}/></button>
        {onStartBilling && <button type="button" className="btn btn-sm btn-primary" onClick={onStartBilling}>
          <ShoppingCart size={16} aria-hidden="true" className="me-1" /> {t('dashboard.startBilling')}
        </button>}
      </div>
    </div>
    <div className="owner-report-filters">
      <label>{t('ownerDash.date')}<input aria-label={t('ownerDash.date')} className="form-control" type="date" min="1900-01-01" max="9998-12-31" value={date} onChange={e=>setDate(e.target.value)}/></label>
      <label>{t('ownerDash.branch')}<select aria-label={t('ownerDash.branch')} className="form-select" value={location} onChange={e=>setLocation(Number(e.target.value))}><option value="0">{t('ownerDash.allBranches')}</option>{dashboard.locations.map(l=><option key={l.id} value={l.id}>{l.name}</option>)}</select></label>
    </div>
    {!date ? <p>{t('ownerDash.chooseDate')}</p> : <>
      <ReadState resource={sales} t={t}/>
      {displayRows?.map(row=><div key={row.currencyCode} className="owner-currency-group">
        <div className="owner-report-caption">{row.currencyCode} · {t('ownerDash.grossSales')}: {money(row.salesTotal,row.currencyCode)}</div>
        <div className="owner-finance-grid">
          <Card id="netSales" currency={row.currencyCode} name={t('ownerDash.netSales')} icon={<TrendingUp size={20}/>} value={money(row.netSales,row.currencyCode)} tone="green"/>
          <Card id="receiptCount" currency={row.currencyCode} name={t('ownerDash.bills')} icon={<Receipt size={20}/>} value={row.receiptCount.toLocaleString(locale)}/>
          <Card id="cashSales" currency={row.currencyCode} name={t('ownerDash.cashSales')} icon={<Banknote size={20}/>} value={money(row.cashSales,row.currencyCode)} tone="green"/>
          <Card id="creditSales" currency={row.currencyCode} name={t('ownerDash.creditSales')} icon={<CreditCard size={20}/>} value={money(row.creditSales,row.currencyCode)}/>
          <Card id="refundTotal" currency={row.currencyCode} name={t('ownerDash.returns')} icon={<RotateCcw size={20}/>} value={money(row.refundTotal,row.currencyCode)} tone="red"/>
          <Card id="creditCollections" currency={row.currencyCode} name={t('ownerDash.collections')} icon={<Wallet size={20}/>} value={money(row.creditCollections,row.currencyCode)}/>
        </div>
      </div>)}
      {displayRows && <p className="owner-report-caption">{t('ownerDash.salesNote')}</p>}
    </>}
  </section>
}
export function OwnerOutstandingSummary({dashboard,reports,onReport}:{dashboard:RetailDashboard;reports:Reports;onReport:()=>void}) {
  const {t,locale}=useLocalization(); const {outstanding}=reports
  const rows=outstanding.read.status==='ready' ? outstanding.read.data.totals : null
  const money=(value:number,code:string)=>new Intl.NumberFormat(locale,{style:'currency',currency:code}).format(value)
  return <section className="content-section owner-report-panel" aria-label={t('ownerDash.customerFinancials')}>
    <div className="owner-report-heading"><h2>{t('ownerDash.customerFinancials')}</h2><button type="button" className="business-setup-alert-link" onClick={onReport}>{t('ownerDash.openReport')} <ArrowRight size={15}/></button></div>
    <p className="owner-report-caption">{t('ownerDash.currentAllBranches')}{outstanding.read.status==='ready' ? ' · '+outstanding.read.data.businessDate : ''}</p>
    <ReadState resource={outstanding} t={t}/>
    {rows && (rows.length ? rows : [{currencyCode:dashboard.business.currencyCode,outstanding:0,overdue:0}]).map(row=><div className="owner-finance-grid owner-finance-two" key={row.currencyCode}>
      <Card id="outstanding" currency={row.currencyCode} name={t('ownerDash.outstanding')} icon={<Wallet size={20}/>} value={money(row.outstanding,row.currencyCode)}/>
      <Card id="overdue" currency={row.currencyCode} name={t('ownerDash.overdue')} icon={<CreditCard size={20}/>} value={money(row.overdue,row.currencyCode)} tone="red"/>
    </div>)}
  </section>
}
export function OwnerRecentInvoices({dashboard,reports,onReport}:{dashboard:RetailDashboard;reports:Reports;onReport:()=>void}) {
  const {t,locale}=useLocalization(); const {invoices,date}=reports
  const format=new Intl.DateTimeFormat(locale,{timeZone:dashboard.business.timeZoneId,dateStyle:'medium',timeStyle:'short'})
  return <section className="content-section business-dashboard-panel owner-report-panel" aria-label={t('ownerDash.recentInvoices')}>
    <div className="owner-report-heading"><h2>{t('ownerDash.recentInvoices')}</h2><button type="button" className="business-setup-alert-link" onClick={onReport}>{t('ownerDash.viewInvoices')} <ArrowRight size={15}/></button></div>
    {!date ? <p>{t('ownerDash.chooseDate')}</p> : <>
      <ReadState resource={invoices} t={t}/>
      {invoices.read.status==='ready' && (invoices.read.data.items.length ? <ul className="business-receipt-activity owner-invoice-list">
        {invoices.read.data.items.slice(0,5).map(row=><li key={row.id} data-invoice-id={row.id}>
          <span><strong>#{row.id}</strong> · {t(row.paymentMethod==='Cash'?'ownerDash.cash':'ownerDash.credit')}<small>{row.locationName ?? dashboard.locations.find(x=>x.id===row.locationId)?.name} · {format.format(new Date(row.postedAtUtc))}</small><small>{t(row.status==='Returned'?'ownerDash.returned':row.status==='Partial return'?'ownerDash.partialReturn':'ownerDash.posted')}</small></span>
          <strong>{new Intl.NumberFormat(locale,{style:'currency',currency:row.currencyCode}).format(row.total)}</strong>
        </li>)}
      </ul> : <p>{t('ownerDash.noInvoices')}</p>)}
    </>}
  </section>
}
