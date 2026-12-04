import { useEffect, useRef, useState } from 'react'
import { Activity, ArrowRight, BarChart3, Boxes, Building2, CreditCard, LayoutDashboard, LogOut, Menu, Package, ReceiptText, Search, Settings2, ShieldCheck, ShoppingCart, Store, Tags, Truck, Users } from 'lucide-react'
import { api, ApiResponseError, resetCsrf, SessionExpiredError, setSessionExpiredHandler, type Business, type RetailDashboard, type User } from './api'
import CashCheckout from './CashCheckout'
import RetailCatalog, { type RetailSection } from './RetailCatalog'
import BusinessOverview from './BusinessOverview'
import type { DashboardReportScope } from './ownerDashboardData'
import BusinessPreview, { type BusinessPreviewModule, type SettingsTab } from './BusinessPreview'
import PlatformAdmin, { type PlatformSection } from './PlatformAdmin'
import PlatformMfaSetup from './PlatformMfaSetup'
import AuthPage from './AuthPage'
import { LanguageSelect, useLocalization } from './Localization'
import { useActionFeedback } from './ActionFeedback'

type Page = 'loading' | 'unavailable' | 'login' | 'register' | 'mfa-setup' | 'businesses' | 'retail' | 'platform'

type RetailPage = RetailSection | 'cash' | 'overview' | 'team' | BusinessPreviewModule
function canOpenRetailWorkspace(details: RetailDashboard) {
  return details.business.typeCode === 'RETAIL' || details.business.retailWorkspace === true
}
function isRetailSection(value: RetailPage): value is RetailSection {
  return value === 'products' || value === 'masters' || value === 'stock' ||
    value === 'purchases' || value === 'suppliers' || value === 'customers'
}

export default function App() {
  const { t, locale } = useLocalization()
  const { clearResolved } = useActionFeedback()
  const [page, setPage] = useState<Page>('loading')
  const [posHeader, setPosHeader] = useState<HTMLDivElement | null>(null)
  const [user, setUser] = useState<User | null>(null)
  const [businesses, setBusinesses] = useState<Business[]>([])
  const canViewPlatform = !!user?.isPlatformOwner && user.mfaVerified
  const [sessionError, setSessionError] = useState('')
  const [businessesLoading, setBusinessesLoading] = useState(false)
  const [businessesError, setBusinessesError] = useState('')
  const [openingBusinessId, setOpeningBusinessId] = useState<number | null>(null)
  const [platformSection, setPlatformSection] = useState<PlatformSection>('overview')
  const [platformAuditEventId, setPlatformAuditEventId] = useState<number | null>(null)
  const [platformBusinessId, setPlatformBusinessId] = useState<number | null>(null)
  const [platformStartCreate, setPlatformStartCreate] = useState(false)
  const [platformSearchDraft, setPlatformSearchDraft] = useState('')
  const [platformBusinessSearch, setPlatformBusinessSearch] = useState('')
  const [platformBusinessStatus, setPlatformBusinessStatus] = useState('')
  const [dashboard, setDashboard] = useState<RetailDashboard | null>(null)
  const [dashboardRefreshing, setDashboardRefreshing] = useState(false)
  const [approvalList, setApprovalList] = useState(false)
  const [stockAlertLocationId, setStockAlertLocationId] = useState<number | null>(null)
  const [billingBusiness, setBillingBusiness] = useState<{ id: number; name: string } | null>(null)
  const [retailPage, setRetailPage] = useState<RetailPage>('overview')
  const [settingsTab, setSettingsTab] = useState<SettingsTab>('general')
  const [initialReportTab, setInitialReportTab] = useState(0)
  const [dashboardReportScope, setDashboardReportScope] = useState<DashboardReportScope>()
  const [error, setError] = useState('')
  const [menuOpen, setMenuOpen] = useState(false)
  const menuToggle = useRef<HTMLButtonElement>(null)
  const businessNav = useRef<HTMLButtonElement>(null)
  const [sessionExpired, setSessionExpired] = useState(false)
  const [authNotice, setAuthNotice] = useState('')
  const sessionVersion = useRef(0)
  const businessesVersion = useRef(0)
  const openVersion = useRef(0)
  const dashboardRefreshVersion = useRef(0)
  const openingBusiness = useRef(false)

  // Invalidate requests synchronously before any old response can update the workspace.
  function invalidatePendingRequests() {
    sessionVersion.current++
    businessesVersion.current++
    openVersion.current++
    dashboardRefreshVersion.current++
    openingBusiness.current = false
  }

  useEffect(() => {
    setSessionExpiredHandler(() => {
      invalidatePendingRequests()
      resetCsrf()
      setBusinessesLoading(false)
      setOpeningBusinessId(null)
      setUser(null)
      setBusinesses([])
      setDashboard(null)
      setMenuOpen(false)
      setError('')
      setBusinessesError('')
      setSessionExpired(true)
      setAuthNotice('')
      setPage('login')
    })
    void initializeSession()
    return () => setSessionExpiredHandler(null)
  }, [])

  async function initializeSession() {
    invalidatePendingRequests()
    const session = sessionVersion.current
    setPage('loading')
    setSessionError('')
    try {
      const me = await api<User>('/auth/me')
      if (session !== sessionVersion.current) return
      setUser(me)
      setSessionExpired(false)
      if (me.isPlatformOwner) {
        setBusinesses([])
        setPlatformSection('overview')
        setPage(me.mfaVerified ? 'platform' : 'mfa-setup')
      } else {
        await loadBusinesses(true, session)
      }
    } catch (cause) {
      if (session !== sessionVersion.current) return
      setUser(null)
      setBusinesses([])
      if (cause instanceof ApiResponseError && cause.status === 401) {
        setPage('login')
      } else {
        setSessionError(message(cause))
        setPage('unavailable')
      }
    }
  }

  useEffect(() => {
    if (!menuOpen) return

    businessNav.current?.focus()
    function onKeyDown(event: KeyboardEvent) {
      if (event.key !== 'Escape') return
      setMenuOpen(false)
      menuToggle.current?.focus()
    }

    window.addEventListener('keydown', onKeyDown)
    return () => window.removeEventListener('keydown', onKeyDown)
  }, [menuOpen])

  async function loadBusinesses(openSingle = false, session = sessionVersion.current) {
    if (session !== sessionVersion.current) return
    const request = ++businessesVersion.current
    openVersion.current++
    dashboardRefreshVersion.current++
    setDashboardRefreshing(false)
    openingBusiness.current = false
    setError('')
    setBusinessesError('')
    setBusinessesLoading(true)
    setOpeningBusinessId(null)
    setDashboard(null)
    setPage('businesses')
    try {
      const list = await api<Business[]>('/businesses')
      if (session !== sessionVersion.current || request !== businessesVersion.current) return
      setBusinesses(list)
      if (openSingle && list.length === 1) await openBusiness(list[0].id, false, session, request)
    } catch (cause) {
      if (session === sessionVersion.current && request === businessesVersion.current &&
          !(cause instanceof SessionExpiredError))
        setBusinessesError(message(cause))
    } finally {
      if (session === sessionVersion.current && request === businessesVersion.current)
        setBusinessesLoading(false)
    }
  }

  async function openBusiness(id: number, showOverview = false,
    session = sessionVersion.current, listRequest = businessesVersion.current) {
    if (openingBusiness.current || session !== sessionVersion.current ||
        listRequest !== businessesVersion.current) return
    const request = ++openVersion.current
    dashboardRefreshVersion.current++
    setDashboardRefreshing(false)
    openingBusiness.current = true
    setError('')
    setOpeningBusinessId(id)
    try {
      const details = await api<RetailDashboard>(`/businesses/${id}/dashboard`)
      if (session !== sessionVersion.current || listRequest !== businessesVersion.current ||
          request !== openVersion.current) return
      if (!canOpenRetailWorkspace(details)) {
        setDashboard(null)
        setPage('businesses')
        setError(`${details.business.typeName} workspace is not available yet.`)
        return
      }
      setApprovalList(false)
      setStockAlertLocationId(null)
      setSettingsTab('general')
      setDashboard(details)
      setRetailPage(!showOverview && details.cashSaleEnabled && details.roleCode === 'Cashier' ? 'cash' : 'overview')
      setPage('retail')
    } catch (cause) {
      if (session === sessionVersion.current && listRequest === businessesVersion.current &&
          request === openVersion.current && !(cause instanceof SessionExpiredError)) {
        setError(message(cause))
        setPage('businesses')
      }
    } finally {
      if (request === openVersion.current) {
        openingBusiness.current = false
        setOpeningBusinessId(null)
      }
    }
  }

  // Keep the current dashboard visible while refreshing live figures.
  // Failed reads must not send an authorized owner out of their workspace.
  async function refreshDashboard(preservePage = false) {
    if (!dashboard) return
    const businessId = dashboard.business.id
    const session = sessionVersion.current
    const listRequest = businessesVersion.current
    const request = ++dashboardRefreshVersion.current
    if (!preservePage) setRetailPage('overview')
    setError('')
    setDashboardRefreshing(true)
    try {
      const details = await api<RetailDashboard>(`/businesses/${businessId}/dashboard`)
      if (session !== sessionVersion.current || listRequest !== businessesVersion.current ||
          request !== dashboardRefreshVersion.current) return
      if (details.business.id !== businessId || !canOpenRetailWorkspace(details)) {
        void loadBusinesses()
        return
      }
      setDashboard(details)
      if (!preservePage)
        setRetailPage(details.roleCode === 'Cashier' && details.cashSaleEnabled ? 'cash' : 'overview')
    } catch (cause) {
      if (session !== sessionVersion.current || listRequest !== businessesVersion.current ||
          request !== dashboardRefreshVersion.current || cause instanceof SessionExpiredError) return
      if (cause instanceof ApiResponseError && (cause.status === 403 || cause.status === 404)) {
        void loadBusinesses()
        return
      }
      setError(`Dashboard refresh failed. Showing previously loaded figures. ${message(cause)}`)
    } finally {
      if (request === dashboardRefreshVersion.current) setDashboardRefreshing(false)
    }
  }

  async function logout() {
    invalidatePendingRequests()
    const session = sessionVersion.current
    try {
      await api<void>('/auth/logout', { method: 'POST' })
      if (session !== sessionVersion.current) return
      resetCsrf()
      setUser(null)
      setDashboard(null)
      setBusinesses([])
      setOpeningBusinessId(null)
      setBusinessesLoading(false)
      setPage('login')
      setSessionExpired(false)
      setBusinessesError('')
      setAuthNotice('')
      setError('')

    } catch (cause) {
      if (session === sessionVersion.current && !(cause instanceof SessionExpiredError))
        setError(message(cause))
    }
  }

  // Keep sidebar transitions consistent; only the overview refreshes dashboard data.
  function navigateRetail(section: RetailPage) {
    clearResolved()
    if (menuOpen) menuToggle.current?.focus()
    setMenuOpen(false)
    setApprovalList(false)
    setError('')
    if (section === 'stock') setStockAlertLocationId(null)
    if (section === 'reports') setInitialReportTab(0)
    setDashboardReportScope(undefined)
    if (dashboard?.roleCode === 'Owner' && (section === 'team' || section === 'masters' || section === 'settings')) {
      setSettingsTab(section === 'team' ? 'staff' : section === 'masters' ? 'masters' : 'general')
      section = 'settings'
    }
    if (section === 'overview' && dashboard) void refreshDashboard()
    else {
      dashboardRefreshVersion.current++
      setDashboardRefreshing(false)
      setRetailPage(section)
    }
  }

  if (page === 'loading')
    return <main className="center-screen" aria-live="polite">Loading your workspace…</main>

  if (page === 'unavailable')
    return <main className="auth-layout">
      <section className="auth-form-container">
        <div className="auth-card" role="alert">
          <h1>Unable to load your session</h1>
          <p className="form-hint">{sessionError || 'Please check your connection and try again.'}</p>
          <button type="button" className="btn btn-primary w-100" onClick={() => void initializeSession()}>Retry connection</button>
        </div>
      </section>
    </main>

  if (page === 'login' || page === 'register')
    return <AuthPage key={page} mode={page} onChange={setPage} onAuthenticated={() => void initializeSession()}
      sessionExpired={sessionExpired} authNotice={authNotice} onRegistered={setAuthNotice} />

  if (page === 'mfa-setup')
    return <PlatformMfaSetup onFinished={() => {
      resetCsrf()
      setUser(null)
      setPage('login')
    }} />

  const isPosView = page === 'retail' && retailPage === 'cash' && !!dashboard?.cashSaleEnabled
  const isOwnerWorkspace = page === 'retail' && dashboard?.roleCode === 'Owner' && !isPosView
  const isBusinessOverview = page === 'retail' && retailPage === 'overview' && !!dashboard && dashboard.roleCode !== 'Cashier'

  return (
    <div className={`app-shell${page === 'platform' ? ' platform-shell' : ''}${isPosView ? ' pos-shell' : ''}${page === 'retail' && dashboard?.roleCode !== 'Cashier' ? ' business-shell' : ''}${isOwnerWorkspace ? ' owner-workspace' : ''}`}>
      {!isPosView && menuOpen && <button type="button" className="sidebar-scrim" aria-label={t('nav.close')}
        onClick={() => { setMenuOpen(false); menuToggle.current?.focus() }} />}
      {!isPosView && <aside id="main-navigation" className={`app-sidebar${menuOpen ? ' is-open' : ''}`}>
        <div className="brand"><span className="brand-mark">B</span>
          <div>Business SaaS<small>{page === 'platform' ? 'Platform Super Admin' :
            page === 'retail' && dashboard?.roleCode === 'Cashier' ? 'Point of Sale' : 'Business Management'}</small></div>
        </div>
        {page === 'retail' && dashboard && <div className="workspace-identity">
          <span>{dashboard.roleCode === 'Cashier' ? 'POINT OF SALE' :
            dashboard.roleCode === 'Owner' ? 'BUSINESS ADMIN' : 'STORE MANAGER'}</span>
          <strong>{dashboard.business.name}</strong>
          <small>{dashboard.roleCode} · {dashboard.locations.length > 1
            ? `${dashboard.locations.length} locations`
            : dashboard.locations[0]?.name ?? 'No location assigned'}</small>
        </div>}
        {!user?.isPlatformOwner && page !== 'platform' && (page === 'businesses' || businesses.length > 1) && <div className="sidebar-heading">{t('nav.account')}</div>}
        {!user?.isPlatformOwner && page !== 'platform' && (page === 'businesses' || businesses.length > 1) && <button type="button" ref={businessNav}
          className={`nav-entry${page === 'businesses' ? ' active' : ''}`}
          aria-current={page === 'businesses' ? 'page' : undefined}
          onClick={() => {
            if (menuOpen) menuToggle.current?.focus()
            setMenuOpen(false)
            setError('')
            void loadBusinesses()
          }}>
          <Building2 size={18} /> {page === 'retail' ? t('nav.switch') : t('nav.myBusinesses')}
        </button>}
        {page === 'retail' && dashboard?.roleCode === 'Owner' && <>
          <div className="sidebar-heading">{t('nav.businessOps')}</div>
          {([
            ['overview', 'nav.dashboard', LayoutDashboard],
            ['cash', 'nav.pos', ShoppingCart],
            ['products', 'nav.products', Package],
            ['purchases', 'nav.purchases', Truck],
            ['stock', 'nav.stock', Boxes],
            ['sales', 'nav.sales', ReceiptText],
            ['customers', 'nav.customers', Users],
            ['suppliers', 'nav.suppliers', Truck],
            ['reports', 'nav.reports', BarChart3],
            ['settings', 'nav.settings', Settings2]
          ] as const).filter(([section]) => section !== 'cash' || dashboard.cashSaleEnabled)
            .map(([section, label, Icon]) => <button key={section} type="button"
              ref={section === 'overview' && businesses.length <= 1 ? businessNav : undefined}
              className={`nav-entry${section === 'cash' ? ' pos-nav-entry' : ''}${['sales', 'reports', 'settings'].includes(section) ? ' business-preview-nav' : ''}${retailPage === section ? ' active' : ''}`}
              aria-current={retailPage === section ? 'page' : undefined}
              onClick={() => navigateRetail(section)}><Icon size={18} /> <span>{t(label)}</span></button>)}
        </>}
        {page === 'retail' && dashboard && dashboard.roleCode !== 'Owner' && <>
          <div className="sidebar-heading">{dashboard.roleCode === 'Cashier' ? t('nav.checkout') : t('nav.businessOps')}</div>
          {([
            ['overview', 'nav.dashboard', LayoutDashboard],
            ['products', 'nav.products', Package],
            ['purchases', 'nav.purchases', ShoppingCart],
            ['stock', 'nav.stock', Boxes],
            ['cash', 'nav.pos', ShoppingCart]
          ] as const).filter(([section]) => dashboard.roleCode === 'Cashier'
            ? (section === 'cash' ? dashboard.cashSaleEnabled : section === 'overview' && !dashboard.cashSaleEnabled)
            : (section !== 'cash' || dashboard.cashSaleEnabled))
            .map(([section, label, Icon]) => <button key={section} type="button"
              ref={section === 'overview' && businesses.length <= 1 ? businessNav : undefined}
              className={`nav-entry${section === 'cash' ? ' pos-nav-entry' : ''}${retailPage === section ? ' active' : ''}`}
              aria-current={retailPage === section ? 'page' : undefined}
              onClick={() => navigateRetail(section)}><Icon size={18} /> {t(label)}</button>)}
          {dashboard.roleCode !== 'Cashier' && <>
            <div className="sidebar-heading">{t('nav.shopSetup')}</div>
            {([
              ['masters', 'nav.masters', Tags],
              ['suppliers', 'nav.suppliers', Truck],
              ['customers', 'nav.customers', Users]
            ] as const).map(([section, label, Icon]) => <button key={section} type="button"
              className={`nav-entry${retailPage === section ? ' active' : ''}`}
              aria-current={retailPage === section ? 'page' : undefined}
              onClick={() => navigateRetail(section)}><Icon size={18} /> {t(label)}</button>)}
          </>}
        </>}
        {canViewPlatform && page === 'platform' && <>
          <div className="sidebar-heading">{t('nav.superAdmin')}</div>
          {([
            ['overview', 'nav.dashboard', LayoutDashboard],
            ['customers', 'nav.customers', Users],
            ['businesses', 'nav.businesses', Building2],
            ['global-products', 'nav.global', Package],
            ['plans', 'nav.plans', CreditCard],
            ['settings', 'nav.platformSettings', Settings2],
            ['audit', 'nav.audit', ShieldCheck],
            ['operations', 'nav.operations', Activity]
          ] as const).filter(([section]) => section !== 'global-products' || user?.globalCatalogueEnabled)
            .map(([section, label, Icon]) => <button key={section}
                ref={section === 'overview' && user?.isPlatformOwner ? businessNav : undefined}
                type="button"
                className={`nav-entry${page === 'platform' && platformSection === section ? ' active' : ''}`}
                aria-current={page === 'platform' && platformSection === section ? 'page' : undefined}
                onClick={() => {
                  if (menuOpen) menuToggle.current?.focus()
                  setMenuOpen(false)
                  setDashboard(null)
                  setError('')

                  setBillingBusiness(null)
                  setPlatformBusinessId(null)
                  setPlatformStartCreate(false)
                  setPlatformBusinessStatus('')
                  setPlatformAuditEventId(null)
                  setPlatformSection(section)
                  setPage('platform')
                }}><Icon size={18} /> {t(label)}</button>)}
        </>}
      </aside>}

      <div className="app-main">
        <header className={`app-topbar${page === 'platform' ? ' platform-topbar' : ''}`}>
          {isPosView && dashboard ? <>
            <div className="pos-topbar-store">
              <strong>{dashboard.business.name}</strong>
            </div>
            <div className="pos-topbar-sale" ref={setPosHeader} />
            <div className="pos-topbar-account">
              <LanguageSelect />
              <span className="pos-topbar-email">{user?.email}</span>
              <button type="button" className="btn btn-outline-secondary btn-sm"
                onClick={() => void logout()}><LogOut size={15} /> {t('common.signOut')}</button>
            </div>
          </> : <>
          {page === 'platform' && <div className="platform-topbar-brand">
            <span className="platform-topbar-logo" aria-hidden="true">B</span>
            <strong>Business SaaS</strong>
            <span className="platform-topbar-badge">Super Admin</span>
          </div>}
          <div className="topbar-title">
            <button type="button" ref={menuToggle} className="mobile-menu-toggle" aria-label={menuOpen ? t('nav.close') : t('nav.open')}
              aria-controls="main-navigation" aria-expanded={menuOpen} onClick={() => setMenuOpen(open => !open)}>
              <Menu size={20} />
            </button>
            <span className="topbar-workspace">
              {page !== 'retail' && <small>{page === 'platform' ? 'PLATFORM SUPER ADMIN' : 'BUSINESS ACCOUNT'}</small>}
              <strong>{page === 'retail' ? (isBusinessOverview ? t('nav.dashboard') : dashboard?.business.name) :
                page === 'platform' ? 'Platform Management' : t('nav.myBusinesses')}</strong>
            </span>
          </div>
          {page === 'platform' && <form className="platform-global-search" role="search" onSubmit={event => {
            event.preventDefault()
            setPlatformStartCreate(false)
            setPlatformBusinessId(null)
            setPlatformBusinessSearch(platformSearchDraft.trim())
            setPlatformBusinessStatus('')
            setPlatformSection('businesses')
          }}>
            <Search size={17} aria-hidden="true" />
            <input type="search" aria-label="Search businesses" value={platformSearchDraft}
              maxLength={100} placeholder="Search businesses…" onChange={event => setPlatformSearchDraft(event.target.value)} />
            <button type="submit" aria-label="Run business search">Search</button>
          </form>}
          <div className="topbar-account">
            <LanguageSelect />
            <span className="account-email">{user?.isPlatformOwner ? 'Platform Owner · ' : ''}{user?.email}</span>
            <button className="btn btn-outline-secondary btn-sm" onClick={() => void logout()}><LogOut size={15} /> {t('common.signOut')}</button>
          </div>
          </>}
        </header>

        <main className={`page-content${isBusinessOverview ? ' business-dashboard-page' : ''}`}
          aria-busy={isBusinessOverview && dashboardRefreshing}>
          {error && <div className="alert alert-danger" role="alert">{error}</div>}

          {page === 'platform' && canViewPlatform && user && <PlatformAdmin key={user.id} userId={user.id} section={platformSection}
            selectedBusinessId={platformBusinessId} billingBusiness={billingBusiness}
            startCreate={platformStartCreate} businessSearch={platformBusinessSearch} businessStatus={platformBusinessStatus}
            auditEventId={platformAuditEventId}
            onViewAudit={id => {
              setPlatformBusinessId(null)
              setPlatformAuditEventId(id ?? null)
              setPlatformSection('audit')
            }}
            onCreateHandled={() => setPlatformStartCreate(false)}
            onSeeBusinesses={status => {
              setPlatformStartCreate(false)
              setPlatformBusinessId(null)
              setPlatformBusinessSearch('')
              setPlatformBusinessStatus(status ?? '')
              setPlatformSection('businesses')
            }}
            onStartCreate={() => { setPlatformBusinessId(null); setPlatformStartCreate(true); setPlatformSection('businesses') }}
            onBilling={business => { setBillingBusiness(business); setPlatformSection('plans') }}
            onChooseBusiness={() => { setPlatformBusinessId(null); setPlatformStartCreate(false); setPlatformSection('businesses') }}
            onViewBusiness={id => {
              setPlatformStartCreate(false)
              setPlatformBusinessId(id)
              setPlatformSection('businesses')
            }} />}

          {page === 'businesses' && (
            <>
              <div className="page-header business-picker-header">
                <div><h1>Choose a business</h1></div>
              </div>
              {businessesLoading ? (
                <section className="empty-state" role="status">
                  <p>Loading assigned businesses…</p>
                </section>
              ) : businessesError ? (
                <section className="empty-state" role="alert">
                  <h2>Unable to load businesses</h2>
                  <p>{businessesError}</p>
                  <button className="btn btn-primary" onClick={() => void loadBusinesses(true)}>Retry loading businesses</button>
                </section>
              ) : businesses.length === 0 ? (
                <section className="empty-state">
                  <Store size={32} />
                  <h2>No business access yet</h2>
                  <p>Ask your administrator to assign your account to a business and role.</p>
                  <button className="btn btn-outline-secondary me-2" onClick={() => void loadBusinesses()}>Refresh access</button>

                </section>
              ) : (
                <div className="business-list business-assigned-list" aria-label="Assigned business workspaces">
                  {businesses.map(business => (
                    <button className="business-row" type="button" key={business.id}
                      aria-label={`Open ${business.name} as ${business.roleCode}`}
                      disabled={openingBusinessId !== null} aria-busy={openingBusinessId === business.id}
                      onClick={() => void openBusiness(business.id)}>
                      <span className="shop-symbol"><Store size={22} /></span>
                      <span className="business-summary"><strong>{business.name}</strong><small>{business.typeName} · {business.countryCode}</small></span>
                      <span className="business-assigned-role">{business.roleCode}</span>
                      {openingBusinessId === business.id
                        ? <span className="business-opening-label">Opening…</span>
                        : <ArrowRight size={18} aria-hidden="true" />}
                    </button>
                  ))}
                </div>
              )}
            </>
          )}

          {page === 'retail' && dashboard && (
            <>
              {!dashboard.canOperate && <div className="alert alert-warning" role="status">
                {dashboard.accessStatus === 'TrialExpired'
                  ? 'Your free trial has ended. Ask the platform administrator to prepare a subscription payment request.'
                  : dashboard.accessStatus === 'Suspended'
                    ? 'This business is suspended. Contact the platform administrator for assistance.'
                    : 'This business has no active subscription. Contact the platform administrator for help.'}
              </div>}
              {retailPage === 'overview' && dashboard.roleCode !== 'Cashier' && <>
                <BusinessOverview key={user?.id + ':' + dashboard.business.id + ':' + dashboard.roleCode} dashboard={dashboard}
                  onNavigate={(section, alertLocationId, reportTab, reportScope) => {
                    navigateRetail(section)
                    if (section === 'stock') setStockAlertLocationId(alertLocationId ?? null)
                    if (section === 'reports') setInitialReportTab(reportTab ?? 0)
                    if (section === 'reports' || section === 'sales') setDashboardReportScope(reportScope)
                  }}
                  onReviewApprovals={() => { setApprovalList(true); setRetailPage('purchases') }} />
              </>}
              {retailPage === 'overview' && dashboard.roleCode === 'Cashier' && !dashboard.cashSaleEnabled &&
                <section className="content-section">
                  <h2>POS checkout is not available</h2>
                  <p>This environment has not enabled POS billing. Ask your shop owner or administrator about checkout availability.</p>
                </section>}
              {retailPage === 'cash' && dashboard.cashSaleEnabled && user && <CashCheckout
                key={user.id + '-' + dashboard.business.id} userId={user.id} dashboard={dashboard} posHeader={posHeader}
                onExit={() => dashboard.roleCode === 'Cashier' ? void loadBusinesses() : navigateRetail('overview')} />}
              {isRetailSection(retailPage) && dashboard.roleCode !== 'Cashier' && user &&
                <RetailCatalog globalCatalogueEnabled={user.globalCatalogueEnabled} userId={user.id} key={user.id + '-' + dashboard.business.id + '-' + retailPage} section={retailPage} approvalsOnly={approvalList}
                  businessId={dashboard.business.id} canOperate={dashboard.canOperate}
                  currencyCode={dashboard.business.currencyCode} locations={dashboard.locations}
                  roleCode={dashboard.roleCode} initialStockAlertLocationId={stockAlertLocationId} />}
              {(retailPage === 'sales' || retailPage === 'reports' || retailPage === 'settings') &&
                dashboard.roleCode === 'Owner' && user && <BusinessPreview key={user.id + '-' + dashboard.business.id + '-' + retailPage}
                  module={retailPage} dashboard={dashboard} userId={user.id}
                  settingsTab={settingsTab} onSettingsTabChange={setSettingsTab} initialReportTab={initialReportTab} dashboardReportScope={dashboardReportScope}
                  onBillingUpdated={() => void refreshDashboard(true)} />}
            </>
          )}
        </main>
        {isOwnerWorkspace && <nav className="owner-mobile-nav" aria-label={t('nav.businessOps')} hidden={menuOpen}>
          {([
            ['overview', 'nav.dashboard', LayoutDashboard],
            ['sales', 'nav.sales', ReceiptText],
            ['stock', 'nav.stock', Boxes],
            ['reports', 'nav.reports', BarChart3]
          ] as const).map(([section, label, Icon]) => <button key={section} type="button"
            aria-current={retailPage === section ? 'page' : undefined}
            onClick={() => navigateRetail(section)}>
            <Icon size={21} aria-hidden="true" /><span>{t(label)}</span>
          </button>)}
          <button type="button" aria-controls="main-navigation" aria-expanded={menuOpen}
            aria-label={t('nav.open')} onClick={() => setMenuOpen(true)}>
            <Menu size={21} aria-hidden="true" />
            <span>{locale.startsWith('hi') ? 'अधिक' : locale.startsWith('ar') ? 'المزيد' : 'More'}</span>
          </button>
        </nav>}
      </div>
    </div>
  )
}

function message(error: unknown): string {
  return error instanceof Error ? error.message : 'Something went wrong. Please try again.'
}
