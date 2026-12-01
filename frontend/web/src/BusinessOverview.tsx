import { ArrowRight, Boxes, ClipboardCheck, Package, ShoppingCart, Store, Truck, Users, UserRound } from 'lucide-react'
import { useLocalization } from './Localization'
import type { RetailDashboard } from './api'
import { useOwnerReports, OwnerSalesSummary, OwnerOutstandingSummary, OwnerRecentInvoices } from './OwnerDashboardReports'
import { stockCounts } from './ownerDashboardData'

type SetupAction = 'masters' | 'products' | 'stock' | 'cash' | 'purchases' | 'customers' | 'suppliers' | 'team' | 'sales' | 'reports'

export default function BusinessOverview({ dashboard, onNavigate, onReviewApprovals }: {
  dashboard: RetailDashboard
  onNavigate: (page: SetupAction, alertLocationId?: number, reportTab?: number) => void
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
  const status = accessStatus === 'Trial' ? 'Trial active' :
    accessStatus === 'TrialExpired' ? 'Trial expired' :
    accessStatus === 'Suspended' ? 'Suspended' :
    dashboard.canOperate ? 'Plan active' : 'Subscription inactive'

  return <div className="business-overview">
    {isOwner ? <div className="owner-dashboard-hero">
      <div className="owner-dashboard-heading"><span className="owner-heading-icon"><Store size={24} aria-hidden="true" /></span>
        <div><h1>{t('ownerDash.title')}</h1><p>{dashboard.business.name}</p></div></div>
      {hasProducts && dashboard.cashSaleEnabled && dashboard.canOperate && locations.length > 0 &&
        <button type="button" className="btn btn-primary owner-start-billing" onClick={() => onNavigate('cash')}>
          <ShoppingCart size={20} /> {t('dashboard.startBilling')} <ArrowRight size={17} aria-hidden="true" />
        </button>}
    </div> : <h1 className="visually-hidden">Business Dashboard</h1>}
    <div className="business-dashboard-summary" aria-label="Subscription status">
      <span>{subscription?.planCode ?? 'No plan'} · {status}
        {subscription?.status === 'Trial' && <>
          {' · '}{accessStatus === 'TrialExpired' ? 'Ended' : 'Ends'}{' '}
          {new Date(subscription.trialEndsAtUtc).toLocaleDateString(undefined, {
            dateStyle: 'medium', timeZone: dashboard.business.timeZoneId
          })}
        </>}
      </span>
    </div>

    {(!hasProducts || (isOwner && dashboard.hasInitializedStock === false)) &&
      <section className="content-section business-setup-panel" aria-labelledby="business-setup-title">
      <h2 id="business-setup-title">Complete store setup</h2>
      <p>{hasProducts ? 'Your catalog is ready for opening stock.' : 'Prepare your product catalog before recording stock.'}</p>
      <p>{locations.length ? 'Store location assigned' : 'A store location must be assigned before posting stock.'}</p>
      <ol className="business-setup-list">
        {!isOwner && <li><span>1</span><button type="button" onClick={() => onNavigate('masters')}>
          Review categories &amp; units <ArrowRight size={15} /></button></li>}
        <li><span>{isOwner ? 1 : 2}</span>{hasProducts ? <span>First product added</span> :
          <button type="button" onClick={() => onNavigate('products')}>
            Add your first product <ArrowRight size={15} /></button>}</li>
        <li><span>{isOwner ? 2 : 3}</span>{hasProducts && locations.length > 0 && dashboard.canOperate
          ? <button type="button" onClick={() => onNavigate('stock')}>
            Record opening stock <ArrowRight size={15} /></button>
          : <span>Record opening stock <small>{!hasProducts ? 'After adding products' :
            locations.length === 0 ? 'Requires a location' : 'Requires an active subscription'}</small></span>}</li>
      </ol>
      {isOwner && <button type="button" className="business-setup-alert-link" onClick={() => onNavigate('masters')}>
        {t('dashboard.optionalMasters')} <ArrowRight size={15} aria-hidden="true" />
      </button>}
    </section>}
    {hasProducts && <>
      <section className="business-operational-section" aria-labelledby="business-overview-title">
        <h2 id="business-overview-title">{isOwner ? t('ownerDash.overview') : 'Business Overview'}</h2>
        {cash && (!reports.enabled || reports.sales.read.status === 'error') && <div className="business-kpi-grid" aria-label={t('ownerDash.cashSnapshot')}>
            <div className="business-kpi-card"><small>{t('ownerDash.cashSnapshot')} · {cash.businessDate}</small>
              <strong>{money.format(cash.total)}</strong>
              <span>{t('ownerDash.allBranches')}</span>
            </div>
            <div className="business-kpi-card"><small>{t('ownerDash.cashBillsSnapshot')} · {cash.businessDate}</small>
              <strong>{cash.billCount.toLocaleString()}</strong>
              <span>{t('ownerDash.allBranches')}</span>
            </div>
        </div>}
      </section>
      {reports.enabled && <>
        <OwnerSalesSummary dashboard={dashboard} reports={reports} onReport={() => onNavigate('reports')} />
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
        <h2 id="business-attention-title">{isOwner ? t('ownerDash.attention') : 'Attention Needed'}</h2>
        {isOwner && <p className="owner-report-caption">{t('ownerDash.allBranches')} · {t('ownerDash.alertScope')}</p>}
        {isOwner && <div className="owner-alert-counts" aria-label={t('ownerDash.allBranches')}>
          <div><span>{t('ownerDash.approvals')}</span><strong data-metric="pendingApprovals">{Number.isSafeInteger(pendingApprovals) && pendingApprovals >= 0 ? pendingApprovals.toLocaleString(locale) : '—'}</strong></div>
          <div><span>{t('ownerDash.lowStock')}</span><strong data-metric="lowStock">{counts ? counts.low.toLocaleString(locale) : '—'}</strong></div>
          <div><span>{t('ownerDash.outOfStock')}</span><strong data-metric="outOfStock">{counts ? counts.out.toLocaleString(locale) : '—'}</strong></div>
        </div>}
        {isOwner && pendingApprovals > 0
          ? <button type="button" className="business-attention-action" onClick={onReviewApprovals}>
              <ClipboardCheck size={17} aria-hidden="true" />
              <span>Review {pendingApprovals} draft purchase {pendingApprovals === 1 ? 'order' : 'orders'}</span>
              <ArrowRight size={16} aria-hidden="true" />
            </button>
          : isOwner && stockAlerts && stockAlerts.count === 0 ? <p>No pending approvals or stock alerts.</p> : null}
        {isOwner && stockAlerts && stockAlerts.count > 0 && <div className="business-stock-alerts">
          <p>{stockAlerts.count.toLocaleString()} stock alerts · {stockAlerts.outOfStockCount.toLocaleString()} out of stock</p>
          <button type="button" className="business-setup-alert-link"
            onClick={() => onNavigate('stock', stockAlerts.items[0]?.locationId)}>
            View stock alerts in Inventory
            <ArrowRight size={15} aria-hidden="true" />
          </button>
          <ul aria-label="Products needing stock attention">
            {stockAlerts.items.map(item => <li key={item.locationId + '-' + item.productId}>
              <span><strong>{item.productName}</strong>
                <small>{item.locationName} · {item.sku}</small></span>
              <span>{item.quantity === 0 ? 'Out of stock' : 'Low stock'}
                <small>{item.quantity} remaining · Alert at {item.reorderLevel}</small></span>
            </li>)}
          </ul>
          <small>Only configured products with recorded stock are monitored.</small>
        </div>}
        {isOwner && !stockAlerts && <button type="button" className="business-setup-alert-link"
          onClick={() => onNavigate('products')}>
          Configure reorder levels in Products to enable stock alerts
          <ArrowRight size={15} aria-hidden="true" />
        </button>}
        {locations.length === 0 && <p role="status">No location assigned. Contact your business administrator.</p>}
      </section>}

      {reports.enabled && <OwnerRecentInvoices dashboard={dashboard} reports={reports} onReport={() => onNavigate('sales')} />}
      {cash && (!reports.enabled || reports.invoices.read.status === 'error') && <section className="content-section business-dashboard-panel" aria-labelledby="business-activity-title">
        <h2 id="business-activity-title">{t('ownerDash.recentActivity')}</h2><p className="owner-report-caption">{t('ownerDash.cashActivityScope')}</p>
        {cash.recentReceipts.length ? (
          <ul className="business-receipt-activity" aria-label="Recent recorded cash sales">
            {cash.recentReceipts.map(receipt => (
              <li key={receipt.id}>
                <span>Cash receipt #{receipt.id}
                  <small><time dateTime={receipt.postedAtUtc}>
                    {receiptDate.format(new Date(receipt.postedAtUtc))}
                  </time></small>
                </span>
                <strong>{money.format(receipt.total)}</strong>
              </li>
            ))}
          </ul>
        ) : <p>No recorded cash sales yet.</p>}
      </section>}
      </div>
    </>}
    {locations.length === 0 && !hasProducts && <p className="business-location-warning" role="status">
      No location assigned. Ask your administrator to review access.
    </p>}
  </div>
}
