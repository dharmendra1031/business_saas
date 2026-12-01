import { ArrowRight, Boxes, ClipboardCheck, Package, Truck, Users, UserRound } from 'lucide-react'
import { useLocalization } from './Localization'
import type { RetailDashboard } from './api'
import { useOwnerReports, OwnerSalesSummary, OwnerOutstandingSummary, OwnerRecentInvoices } from './OwnerDashboardReports'
import { stockCounts, type DashboardReportScope } from './ownerDashboardData'

type SetupAction = 'masters' | 'products' | 'stock' | 'cash' | 'purchases' | 'customers' | 'suppliers' | 'team' | 'sales' | 'reports'

export default function BusinessOverview({ dashboard, onNavigate, onReviewApprovals }: {
  dashboard: RetailDashboard
  onNavigate: (page: SetupAction, alertLocationId?: number, reportTab?: number, reportScope?: DashboardReportScope) => void
  onReviewApprovals: () => void
}) {
  const { t, locale } = useLocalization()
  const reports = useOwnerReports(dashboard)
  const { roleCode, locations, subscription, accessStatus, hasProducts, pendingApprovals } = dashboard
  const isOwner = roleCode === 'Owner'
  // Owner-only figures must remain hidden even if a server response is malformed.
  const cash = isOwner ? dashboard.cashSalesToday : null
  const stockAlerts = isOwner ? dashboard.stockAlerts : null
  const counts = stockCounts(stockAlerts)
  const money = new Intl.NumberFormat(locale, {
    style: 'currency', currency: dashboard.business.currencyCode
  })
  const receiptDate = new Intl.DateTimeFormat(locale, {
    dateStyle: 'medium', timeStyle: 'short', timeZone: dashboard.business.timeZoneId
  })
  const status = accessStatus === 'Trial' ? t('dashboard.trialActive') :
    accessStatus === 'TrialExpired' ? t('dashboard.trialExpired') :
    accessStatus === 'Suspended' ? t('dashboard.suspended') :
    dashboard.canOperate ? t('dashboard.planActive') : t('dashboard.subscriptionInactive')

  return <div className="business-overview">
    <h1 className="visually-hidden">{t('ownerDash.title')}</h1>
    {(!isOwner || !dashboard.canOperate) && <div className="business-dashboard-summary" aria-label={t('dashboard.subscriptionStatus')}>
      <span>{subscription?.planCode ?? t('dashboard.noPlan')} · {status}
        {subscription?.status === 'Trial' && <>
          {' · '}{accessStatus === 'TrialExpired' ? t('dashboard.trialEnded') : t('dashboard.trialEnds')}{' '}
          {new Date(subscription.trialEndsAtUtc).toLocaleDateString(locale, {
            dateStyle: 'medium', timeZone: dashboard.business.timeZoneId
          })}
        </>}
      </span>
    </div>}

    {(!hasProducts || (isOwner && dashboard.hasInitializedStock === false)) &&
      <section className="content-section business-setup-panel" aria-labelledby="business-setup-title">
      <h2 id="business-setup-title">{t('dashboard.setupTitle')}</h2>
      <p>{hasProducts ? t('dashboard.setupCatalogReady') : t('dashboard.setupPrepareCatalog')}</p>
      <p>{locations.length ? t('dashboard.setupLocationAssigned') : t('dashboard.setupLocationRequired')}</p>
      <ol className="business-setup-list">
        {!isOwner && <li><span>1</span><button type="button" onClick={() => onNavigate('masters')}>
          {t('dashboard.setupMasters')} <ArrowRight size={15} /></button></li>}
        <li><span>{isOwner ? 1 : 2}</span>{hasProducts ? <span>{t('dashboard.setupFirstAdded')}</span> :
          <button type="button" onClick={() => onNavigate('products')}>
            {t('dashboard.setupAddFirst')} <ArrowRight size={15} /></button>}</li>
        <li><span>{isOwner ? 2 : 3}</span>{hasProducts && locations.length > 0 && dashboard.canOperate
          ? <button type="button" onClick={() => onNavigate('stock')}>
            {t('dashboard.setupOpening')} <ArrowRight size={15} /></button>
          : <span>{t('dashboard.setupOpening')} <small>{!hasProducts ? t('dashboard.setupAfterProducts') :
            locations.length === 0 ? t('dashboard.setupNeedsLocation') : t('dashboard.setupNeedsSubscription')}</small></span>}</li>
      </ol>
      {isOwner && <button type="button" className="business-setup-alert-link" onClick={() => onNavigate('masters')}>
        {t('dashboard.optionalMasters')} <ArrowRight size={15} aria-hidden="true" />
      </button>}
    </section>}
    {hasProducts && <>
      {(!isOwner || (cash && (!reports.enabled || reports.sales.read.status === 'error'))) && <section className="business-operational-section" aria-labelledby="business-overview-title">
        <h2 id="business-overview-title" className={isOwner ? 'visually-hidden' : undefined}>{t('ownerDash.overview')}</h2>
        {cash && (!reports.enabled || reports.sales.read.status === 'error') && <div className="business-kpi-grid" aria-label={t('ownerDash.cashSnapshot')}>
            <div className="business-kpi-card"><small>{t('ownerDash.cashSnapshot')} · {cash.businessDate}</small>
              <strong>{money.format(cash.total)}</strong>
              <span>{t('ownerDash.allBranches')}</span>
            </div>
            <div className="business-kpi-card"><small>{t('ownerDash.cashBillsSnapshot')} · {cash.businessDate}</small>
              <strong>{cash.billCount.toLocaleString(locale)}</strong>
              <span>{t('ownerDash.allBranches')}</span>
            </div>
        </div>}
      </section>}
      {reports.enabled && <>
        <OwnerSalesSummary dashboard={dashboard} reports={reports} onReport={() => onNavigate('reports', undefined, 0, reports.date ? { date: reports.date, locationId: reports.location } : undefined)}
          onStartBilling={dashboard.cashSaleEnabled && dashboard.canOperate ? () => onNavigate('cash') : undefined} />
        <OwnerOutstandingSummary dashboard={dashboard} reports={reports} onReport={() => onNavigate('reports', undefined, 1)} />
      </>}
      {isOwner && <section className="content-section business-owner-actions" aria-label={t('dashboard.quickActions')}>
        <div className="business-owner-actions-header">
          <h2>{t('dashboard.quickActions')}</h2>

        </div>
        <div className="business-owner-actions-grid">
          {([
            ['purchases', 'dashboard.managePurchases', Truck],
            ['products', 'dashboard.manageProducts', Package],
            ['stock', 'dashboard.manageStock', Boxes],
            ['customers', 'dashboard.manageCustomers', Users],
            ['suppliers', 'dashboard.manageSuppliers', Truck],
            ['team', 'dashboard.manageStaff', UserRound]
          ] as const).map(([section, label, Icon]) =>
            <button type="button" key={section} onClick={() => onNavigate(section)}>
              <Icon size={19} aria-hidden="true" /><span>{t(label)}</span>
            </button>)}
        </div>
      </section>}

      <div className="owner-dashboard-detail-grid">
      {(isOwner || locations.length === 0) && <section className="content-section business-dashboard-panel" aria-labelledby="business-attention-title">
        <h2 id="business-attention-title">{t('ownerDash.attention')}</h2>
        {isOwner && <p className="owner-report-caption">{t('ownerDash.allBranches')} · {t('ownerDash.alertScope')}</p>}
        {isOwner && <div className="owner-alert-counts" aria-label={t('ownerDash.allBranches')}>
          <div><span>{t('ownerDash.approvals')}</span><strong data-metric="pendingApprovals">{Number.isSafeInteger(pendingApprovals) && pendingApprovals >= 0 ? pendingApprovals.toLocaleString(locale) : '—'}</strong></div>
          <div><span>{t('ownerDash.lowStock')}</span><strong data-metric="lowStock">{counts ? counts.low.toLocaleString(locale) : '—'}</strong></div>
          <div><span>{t('ownerDash.outOfStock')}</span><strong data-metric="outOfStock">{counts ? counts.out.toLocaleString(locale) : '—'}</strong></div>
        </div>}
        {isOwner && pendingApprovals > 0
          ? <button type="button" className="business-attention-action" onClick={onReviewApprovals}>
              <ClipboardCheck size={17} aria-hidden="true" />
              <span>{t(pendingApprovals === 1 ? 'dashboard.reviewPurchaseOne' : 'dashboard.reviewPurchaseMany').replace('{count}', pendingApprovals.toLocaleString(locale))}</span>
              <ArrowRight size={16} aria-hidden="true" />
            </button>
          : isOwner && stockAlerts && stockAlerts.count === 0 ? <p>{t('dashboard.noAlerts')}</p> : null}
        {isOwner && stockAlerts && stockAlerts.count > 0 && <div className="business-stock-alerts">
          <p>{t('dashboard.stockAlertTotals').replace('{count}', stockAlerts.count.toLocaleString(locale)).replace('{out}', stockAlerts.outOfStockCount.toLocaleString(locale))}</p>
          <button type="button" className="business-setup-alert-link"
            onClick={() => onNavigate('stock', stockAlerts.items[0]?.locationId)}>
            {t('dashboard.viewStockAlerts')}
            <ArrowRight size={15} aria-hidden="true" />
          </button>
          <ul aria-label={t('dashboard.stockAlertList')}>
            {stockAlerts.items.map(item => <li key={item.locationId + '-' + item.productId}>
              <span><strong>{item.productName}</strong>
                <small>{item.locationName} · {item.sku}</small></span>
              <span>{item.quantity === 0 ? t('ownerDash.outOfStock') : t('ownerDash.lowStock')}
                <small>{t('dashboard.stockAlertQuantity').replace('{quantity}', item.quantity.toLocaleString(locale)).replace('{level}', item.reorderLevel.toLocaleString(locale))}</small></span>
            </li>)}
          </ul>
          <small>{t('dashboard.stockAlertScope')}</small>
        </div>}
        {isOwner && !stockAlerts && <button type="button" className="business-setup-alert-link"
          onClick={() => onNavigate('products')}>
          {t('dashboard.configureReorder')}
          <ArrowRight size={15} aria-hidden="true" />
        </button>}
        {locations.length === 0 && <p role="status">{t('dashboard.noLocation')}</p>}
      </section>}

      {reports.enabled && <OwnerRecentInvoices dashboard={dashboard} reports={reports} onReport={() => onNavigate('sales', undefined, undefined, reports.date ? { date: reports.date, locationId: reports.location } : undefined)} />}
      {cash && (!reports.enabled || reports.invoices.read.status === 'error') && <section className="content-section business-dashboard-panel" aria-labelledby="business-activity-title">
        <h2 id="business-activity-title">{t('ownerDash.recentActivity')}</h2><p className="owner-report-caption">{t('ownerDash.cashActivityScope')}</p>
        {cash.recentReceipts.length ? (
          <ul className="business-receipt-activity" aria-label={t('dashboard.recentCashSales')}>
            {cash.recentReceipts.map(receipt => (
              <li key={receipt.id}>
                <span>{t('dashboard.cashReceipt').replace('{id}', String(receipt.id))}
                  <small><time dateTime={receipt.postedAtUtc}>
                    {receiptDate.format(new Date(receipt.postedAtUtc))}
                  </time></small>
                </span>
                <strong>{money.format(receipt.total)}</strong>
              </li>
            ))}
          </ul>
        ) : <p>{t('dashboard.noCashSales')}</p>}
      </section>}
      </div>
    </>}
    {locations.length === 0 && !hasProducts && <p className="business-location-warning" role="status">
      {t('dashboard.noLocationReview')}
    </p>}
  </div>
}
