import { useEffect, useRef, useState, type FormEvent } from 'react'
import { ArrowLeft, ArrowRight, Building2, CheckCircle2, RefreshCw, Search, ShieldCheck, UserRound, Users, XCircle } from 'lucide-react'
import { api, post, SessionExpiredError } from './api'

interface Customer {
  id: number
  email: string
  emailConfirmed: boolean
  ownedBusinessCount: number
}

interface CustomerPage {
  items: Customer[]
  total: number
  page: number
  pageSize: number
}

interface OwnedBusiness {
  id: number
  name: string
  typeName: string
  planCode: string | null
  subscriptionStatus: string | null
  accessStatus?: string | null
}

interface CustomerDetails {
  id: number
  email: string
  emailConfirmed: boolean
  businesses: OwnedBusiness[]
  canResetPassword?: boolean
}

function VerificationBadge({ confirmed }: { confirmed: boolean }) {
  return <span className={`platform-state-pill ${confirmed ? 'is-active' : 'is-muted'}`}>
    {confirmed ? <CheckCircle2 size={13} aria-hidden="true" /> : <XCircle size={13} aria-hidden="true" />}
    {confirmed ? 'Approved' : 'Not approved'}
  </span>
}

export default function PlatformCustomers({ onViewBusiness }: { onViewBusiness: (businessId: number) => void }) {
  const [search, setSearch] = useState('')
  const [term, setTerm] = useState('')
  const [verification, setVerification] = useState('')
  const filtered = !!(term || verification)
  const [page, setPage] = useState(1)
  const [reload, setReload] = useState(0)
  const [list, setList] = useState<CustomerPage | null>(null)
  const [details, setDetails] = useState<CustomerDetails | null>(null)
  const [error, setError] = useState('')
  const [loading, setLoading] = useState(true)
  const [detailLoading, setDetailLoading] = useState(false)
  const [resetting, setResetting] = useState(false)
  const [password, setPassword] = useState('')
  const [confirmation, setConfirmation] = useState('')
  const [reason, setReason] = useState('')
  const [resetBusy, setResetBusy] = useState(false)
  const [notice, setNotice] = useState('')
  const detailRequest = useRef<AbortController | null>(null)

  function cancelDetailRequest() {
    detailRequest.current?.abort()
    detailRequest.current = null
    setDetailLoading(false)
  }
  useEffect(() => () => detailRequest.current?.abort(), [])

  function clearReset() {
    setResetting(false); setPassword(''); setConfirmation(''); setReason('')
  }

  async function resetPassword(event: FormEvent) {
    event.preventDefault()
    if (!details?.canResetPassword || resetBusy || password.length < 12 ||
        password !== confirmation || reason.trim().length < 10) return
    setResetBusy(true); setError(''); setNotice('')
    try {
      await post<void>('/platform/owner-accounts/' + details.id + '/reset-password',
        { password, reason: reason.trim() })
      setNotice('Owner password reset. Previous sessions signed out.')
    } catch (cause) {
      if (!(cause instanceof SessionExpiredError))
        setError((cause instanceof Error ? cause.message : 'Unable to confirm password reset.') + ' Verify the account before retrying.')
    } finally { clearReset(); setResetBusy(false) }
  }

  useEffect(() => {
    const controller = new AbortController()
    setLoading(true)
    setError('')
    const params = new URLSearchParams({ page: String(page), search: term })
    if (verification) params.set('emailConfirmed', verification)
    api<CustomerPage>(`/platform/customers?${params}`, { signal: controller.signal })
      .then(result => { if (!controller.signal.aborted) setList(result) })
      .catch(cause => {
        if (controller.signal.aborted || cause instanceof SessionExpiredError) return
        setList(null)
        setError('Unable to load customer accounts. Check your access and retry.')
      })
      .finally(() => { if (!controller.signal.aborted) setLoading(false) })
    return () => controller.abort()
  }, [term, page, reload, verification])

  async function openCustomer(id: number) {
    cancelDetailRequest()
    const controller = new AbortController()
    detailRequest.current = controller
    setError('')
    setDetailLoading(true)
    clearReset(); setNotice('')
    try {
      const result = await api<CustomerDetails>(`/platform/customers/${id}`, { signal: controller.signal })
      if (!controller.signal.aborted && detailRequest.current === controller) setDetails(result)
    } catch (cause) {
      if (!controller.signal.aborted && !(cause instanceof SessionExpiredError))
        setError('Unable to open customer details. Please retry.')
    } finally {
      if (detailRequest.current === controller) {
        detailRequest.current = null
        setDetailLoading(false)
      }
    }
  }

  function applySearch(event: FormEvent) {
    event.preventDefault()
    cancelDetailRequest()
    setPage(1)
    setTerm(search.trim())
    setDetails(null)
  }

  function closeDetails() {
    cancelDetailRequest()
    setDetails(null)
    clearReset(); setNotice('')
    setError('')
  }

  if (details) return <div className="platform-customer-page">
    <div className="page-header">
      <div>
        <button type="button" className="back-link" disabled={resetBusy} onClick={closeDetails}>
          <ArrowLeft size={16} /> All Customers
        </button>
        <span className="platform-kicker">CUSTOMER ACCOUNTS</span>
        <h1>Customer Details</h1>
        <p>Account #{details.id} · Platform identity and associated businesses</p>
      </div>
    </div>
    {error && <div className="alert alert-danger" role="alert">{error}</div>}
    <section className="content-section platform-customer-profile" aria-label="Customer identity">
      <span className="platform-customer-avatar is-large" aria-hidden="true"><UserRound size={29} /></span>
      <div className="platform-customer-profile-info">
        <h2>{details.email}</h2>
        <p>{details.businesses.length} linked {details.businesses.length === 1 ? 'business' : 'businesses'}</p>
        <VerificationBadge confirmed={details.emailConfirmed} />
      </div>
      {details.canResetPassword ? <button type="button" className="btn btn-outline-primary btn-sm" disabled={resetBusy || resetting}
        onClick={() => { setResetting(true); setNotice(''); setError('') }}>Reset password</button> :
        <span className="platform-customer-account-state"><ShieldCheck size={16} /> Read-only access</span>}
    </section>
    {notice && <div className="alert alert-success" role="status">{notice}</div>}
    {resetting && <section className="content-section"><h2>Reset Owner password</h2>
      <p>Set a new password for {details.email}. All previous sessions will be signed out.</p>
      <form onSubmit={event => void resetPassword(event)}>
        <div className="form-grid">
          <div><label className="form-label" htmlFor="reset-owner-password">New password</label>
            <input id="reset-owner-password" type="password" className="form-control" autoComplete="new-password"
              required minLength={12} maxLength={128} disabled={resetBusy} value={password} onChange={e => setPassword(e.target.value)} /></div>
          <div><label className="form-label" htmlFor="reset-owner-confirm">Confirm password</label>
            <input id="reset-owner-confirm" type="password" className="form-control" autoComplete="new-password"
              required minLength={12} maxLength={128} disabled={resetBusy} value={confirmation} onChange={e => setConfirmation(e.target.value)} /></div>
          <div><label className="form-label" htmlFor="reset-owner-reason">Reason</label>
            <input id="reset-owner-reason" className="form-control" required minLength={10} maxLength={200} disabled={resetBusy}
              value={reason} onChange={e => setReason(e.target.value)} /></div>
        </div>
        <div className="form-footer"><button type="button" className="btn btn-outline-secondary" disabled={resetBusy} onClick={clearReset}>Cancel</button>
          <button type="submit" className="btn btn-primary" disabled={resetBusy || password.length < 12 || password !== confirmation || reason.trim().length < 10}>Confirm reset</button></div>
      </form>
    </section>}
    <section className="content-section platform-directory-card" aria-label="Owned businesses">
      <div className="platform-directory-heading">
        <div><h2>Associated Businesses</h2><p>Subscription and ownership metadata only</p></div>
        <span className="platform-data-tag">Read only</span>
      </div>
      {details.businesses.length === 0 ? <div className="platform-directory-empty">
        <Building2 size={30} />
        <h3>No businesses assigned</h3>
        <p>A Super Admin must provision a business and assign this approved account as Owner.</p>
      </div> : <div className="table-responsive">
        <table className="table table-sm platform-table platform-directory-table">
          <thead><tr><th scope="col">Business</th><th scope="col">Type</th>
            <th scope="col">Plan</th><th scope="col">Subscription</th>
            <th scope="col" className="text-end">Action</th></tr></thead>
          <tbody>{details.businesses.map(business => {
            const status = business.accessStatus ?? business.subscriptionStatus
            return <tr key={business.id}>
            <td><strong>{business.name}</strong><small className="d-block text-secondary">#{business.id}</small></td>
            <td>{business.typeName}</td>
            <td><span className="platform-plan-pill">{business.planCode ?? 'Not assigned'}</span></td>
            <td><span className={`platform-state-pill ${status === 'Active' ? 'is-active' :
              status === 'Trial' ? 'is-trial' : 'is-muted'}`}>
              {status === 'TrialExpired' ? 'Trial expired' : status ?? 'No subscription'}</span></td>
            <td className="text-end"><button type="button" className="btn btn-outline-secondary btn-sm"
              onClick={() => onViewBusiness(business.id)}>View Business <ArrowRight size={14} /></button></td>
          </tr>})}</tbody>
        </table>
      </div>}
    </section>
    <p className="platform-directory-note">This page does not expose shop sales, stock, customer orders or POS transactions.</p>
  </div>

  return <div className="platform-customer-page">
    <div className="page-header">
      <div>
        <span className="platform-kicker">PLATFORM MANAGEMENT</span>
        <h1>Customers</h1>
        <p>Manage business Owner accounts and their businesses. Staff accounts are excluded. No shop records are accessible here.</p>
      </div>
      <button className="btn btn-outline-secondary btn-sm" type="button" disabled={loading}
        onClick={() => { cancelDetailRequest(); setReload(value => value + 1) }}><RefreshCw size={15} /> Refresh</button>
    </div>
    <section className="content-section platform-directory-card" aria-label="Customer account directory">
      <div className="platform-directory-heading">
        <div><h2>Customer Directory</h2><p>{list && !loading ?
          `${list.total.toLocaleString()} matching accounts` : 'Platform customer accounts'}</p></div>
        <span className="platform-data-tag">Account registry</span>
      </div>
      <form className="platform-search platform-directory-search" role="search" onSubmit={applySearch}>
        <div className="platform-directory-search-field">
          <label className="visually-hidden" htmlFor="customer-search">Customer email search</label>
          <Search size={18} aria-hidden="true" />
          <input id="customer-search" className="form-control" type="search"
            placeholder="Search by customer email" maxLength={100} value={search}
            onChange={event => setSearch(event.target.value)} />
        </div>
        <select className="form-select platform-directory-filter" aria-label="Filter by account approval"
          value={verification} onChange={event => { cancelDetailRequest(); setVerification(event.target.value); setPage(1) }}>
          <option value="">All approval statuses</option>
          <option value="true">Approved</option>
          <option value="false">Not approved</option>
        </select>
        <button className="btn btn-primary" type="submit">Search</button>
        {(filtered || search) && <button className="btn btn-outline-secondary" type="button"
          onClick={() => { cancelDetailRequest(); setSearch(''); setTerm(''); setVerification(''); setPage(1) }}>Clear</button>}
      </form>
      {error && <div className="alert alert-danger" role="alert">{error}
        <button type="button" className="btn btn-outline-secondary btn-sm ms-2"
          onClick={() => { cancelDetailRequest(); setReload(value => value + 1) }}>Retry</button>
      </div>}
      {detailLoading && <p role="status" className="text-secondary small px-3">Opening customer details…</p>}
      {loading ? <div className="platform-directory-loading" role="status">
        <span className="spinner-border spinner-border-sm" aria-hidden="true" /> Loading customer accounts…
      </div> : list?.total === 0 ? <div className="platform-directory-empty" role="status">
        <Users size={32} />
        <h3>{filtered ? 'No matching accounts' : 'No registered customer accounts'}</h3>
        <p>{filtered ? 'Try another email address or clear the filters.' :
          'New customer accounts will appear after administrator account creation and provisioning.'}</p>
      </div> : list && <>
        <div className="table-responsive">
          <table className="table table-sm platform-table platform-directory-table">
            <thead><tr><th scope="col">Customer</th><th scope="col">Account Approval</th>
              <th scope="col">Owned Businesses</th><th scope="col" className="text-end">Action</th></tr></thead>
            <tbody>{list.items.map(customer => <tr key={customer.id}>
              <td><span className="platform-business-cell">
                <span className="platform-customer-avatar" aria-hidden="true"><UserRound size={18} /></span>
                <span><strong>{customer.email}</strong><small>Customer #{customer.id}</small></span>
              </span></td>
              <td><VerificationBadge confirmed={customer.emailConfirmed} /></td>
              <td>{customer.ownedBusinessCount.toLocaleString()}</td>
              <td className="text-end"><button className="btn btn-outline-secondary btn-sm" type="button"
                aria-label={`View customer ${customer.email}`} disabled={detailLoading}
                onClick={() => void openCustomer(customer.id)}>View <ArrowRight size={14} /></button></td>
            </tr>)}</tbody>
          </table>
        </div>
        <div className="platform-summary platform-directory-pagination">
          <p>{list.items.length ?
            `Showing ${(page - 1) * list.pageSize + 1}–${(page - 1) * list.pageSize + list.items.length} of ${list.total}` :
            `No customer accounts on page ${page}`}</p>
          {(page > 1 || page * list.pageSize < list.total) && <div className="platform-directory-pages">
            <button type="button" className="btn btn-outline-secondary btn-sm"
              disabled={page <= 1} onClick={() => { cancelDetailRequest(); setPage(value => value - 1) }}>Previous</button>
            <span>Page {page}</span>
            <button type="button" className="btn btn-outline-secondary btn-sm"
              disabled={page * list.pageSize >= list.total} onClick={() => { cancelDetailRequest(); setPage(value => value + 1) }}>Next</button>
          </div>}
        </div>
      </>}
    </section>
    <p className="platform-directory-note">Owner passwords are managed by Super Admin. Staff credentials are managed only by their business owner.</p>
  </div>
}
