import { useEffect, useRef, useState, type FormEvent } from 'react'
import { MasterLookup } from './LookupDialog'
import { ArrowLeft, ArrowRight, Building2, CheckCircle2, ShieldCheck, Store, UserRound } from 'lucide-react'
import { api, ApiResponseError, operationKey, post, SessionExpiredError, type BusinessMarket, type BusinessType } from './api'

type VerifiedOwner = { id: number; email: string; verified: boolean }
type ProvisioningSubtype = { id: number; businessTypeId: number; code: string; name: string }
type ProvisioningEligibility = {
  types: BusinessType[]
  subtypes?: ProvisioningSubtype[]
  block: { code: string; message: string } | null
  trialDays: number | null
}
type ProvisioningResult = { id: number; alreadyExists: boolean; trialEndsAtUtc: string }
type PendingProvision = {
  name: string; businessTypeId: number; businessSubtypeId?: number | null; countryCode: string; currencyCode: string;
  timeZoneId: string; ownerEmail: string; locationName: string; planCode: 'STARTER';
  requestKey: string; expectedTrialDays: number
}
type Recovery = { payload: PendingProvision | null; blocked: boolean }
function readPending(storageKey: string): Recovery {
  try {
    const raw = sessionStorage.getItem(storageKey)
    if (!raw) return { payload: null, blocked: false }
    const p = JSON.parse(raw) as PendingProvision
    if (!p || !Number.isSafeInteger(p.businessTypeId) || p.businessTypeId <= 0 ||
        (p.businessSubtypeId != null && (!Number.isSafeInteger(p.businessSubtypeId) || p.businessSubtypeId <= 0)) ||
        p.planCode !== 'STARTER' || !Number.isInteger(p.expectedTrialDays) ||
        p.expectedTrialDays < 1 || p.expectedTrialDays > 90 ||
        ![p.name,p.countryCode,p.currencyCode,p.timeZoneId,p.ownerEmail,p.locationName,p.requestKey].every(x => typeof x === 'string' && x.trim().length > 0) ||
        p.requestKey.length < 12 || p.requestKey.length > 80) return { payload: null, blocked: true }
    return { payload: p, blocked: false }
  } catch { return { payload: null, blocked: true } }
}
function samePending(a: PendingProvision, b: PendingProvision) {
  return JSON.stringify(a) === JSON.stringify(b)
}
function savePending(storageKey: string, payload: PendingProvision) {
  const current = readPending(storageKey)
  if (current.blocked || (current.payload && !samePending(current.payload,payload)))
    throw new Error('An earlier business creation must be recovered before starting another.')
  sessionStorage.setItem(storageKey, JSON.stringify(payload))
  const saved = readPending(storageKey)
  if (!saved.payload || !samePending(saved.payload,payload)) throw new Error('Unable to preserve the request safely.')
}
function clearPending(storageKey: string, payload: PendingProvision) {
  const current = readPending(storageKey)
  if (current.payload && samePending(current.payload,payload)) sessionStorage.removeItem(storageKey)
}
const steps = ['Business Details', 'Owner & Access', 'Plan & Location', 'Review']

function validOwner(value: VerifiedOwner, email: string) {
  return value?.verified === true && Number.isSafeInteger(value.id) && value.id > 0 &&
    typeof value.email === 'string' && value.email.trim().toLowerCase() === email.trim().toLowerCase()
}

export default function PlatformCreateBusiness({ userId, onCancel, onCreated }: {
  userId: number
  onCancel: () => void
  onCreated: (id: number) => void
}) {
  const storageKey = 'business-saas.platform-provision.v1.' + userId
  const [recovery] = useState(() => readPending(storageKey))
  const [completedPayload, setCompletedPayload] = useState<PendingProvision | null>(null)
  const [step, setStep] = useState(0)
  const [types, setTypes] = useState<BusinessType[]>([])
  const [subtypes, setSubtypes] = useState<ProvisioningSubtype[]>([])
  const [markets, setMarkets] = useState<BusinessMarket[]>([])
  const [trialDays, setTrialDays] = useState<number | null>(null)
  const [loading, setLoading] = useState(true)
  const [loadError, setLoadError] = useState('')
  const [refresh, setRefresh] = useState(0)

  const [name, setName] = useState('')
  const [typeId, setTypeId] = useState(0)
  const [subtypeId, setSubtypeId] = useState<number | null>(null)
  const [countryCode, setCountryCode] = useState('')
  const market = markets.find(x => x.code === countryCode)
  const [currency, setCurrency] = useState('')
  const [timeZone, setTimeZone] = useState('')
  const [ownerEmail, setOwnerEmail] = useState('')
  const [owner, setOwner] = useState<VerifiedOwner | null>(null)
  const [missingOwner, setMissingOwner] = useState(false)
  const [ownerPassword, setOwnerPassword] = useState('')
  const [ownerPasswordConfirm, setOwnerPasswordConfirm] = useState('')
  const [accountReason, setAccountReason] = useState('')
  const [accountConfirmed, setAccountConfirmed] = useState(false)
  const [location, setLocation] = useState('Main Shop')
  const [key] = useState(operationKey)
  const [busy, setBusy] = useState(false)
  const actionLock = useRef(false)
  const [error, setError] = useState('')
  const [submissionUncertain, setSubmissionUncertain] = useState(false)
  const [confirmed, setConfirmed] = useState(false)
  const [result, setResult] = useState<ProvisioningResult | null>(null)

  useEffect(() => {
    if (recovery.payload || recovery.blocked) return
    const controller = new AbortController()
    setLoading(true)
    Promise.all([
      api<ProvisioningEligibility>('/platform/provisioning-eligibility', { signal: controller.signal }),
      api<BusinessMarket[]>('/business-markets', { signal: controller.signal })
    ]).then(([eligibility, availableMarkets]) => {
      if (controller.signal.aborted) return
      setTypes(eligibility.types)
      setSubtypes(eligibility.subtypes ?? [])
      setMarkets(availableMarkets)
      setTrialDays(eligibility.trialDays)
      setLoadError(eligibility.block?.message ?? '')
    }).catch(cause => {
      if (controller.signal.aborted || cause instanceof SessionExpiredError) return
      setLoadError('Unable to load available business setup options.')
    }).finally(() => { if (!controller.signal.aborted) setLoading(false) })
    return () => controller.abort()
  }, [refresh, recovery])

  async function verifyOwner(event: FormEvent) {
    event.preventDefault()
    if (actionLock.current || busy) return
    actionLock.current = true
    setConfirmed(false)
    setError('')
    setBusy(true)
    setOwner(null)
    setMissingOwner(false)
    try {
      const result = await api<VerifiedOwner>('/platform/owner-lookup?email=' +
        encodeURIComponent(ownerEmail.trim()))
      if (!validOwner(result, ownerEmail)) throw new Error('Owner verification did not match the requested account. Retry verification.')
      setOwner(result)
      setOwnerPassword('')
      setOwnerPasswordConfirm('')
      setStep(2)
    } catch (cause) {
      if (!(cause instanceof SessionExpiredError)) {
        setMissingOwner(cause instanceof ApiResponseError && cause.status === 404)
        setError(cause instanceof Error ? cause.message : 'Unable to verify owner account.')
      }
    } finally { actionLock.current = false; setBusy(false) }
  }

  async function createOwnerAccount() {
    if (actionLock.current || busy || !missingOwner || !accountConfirmed || ownerPassword.length < 12 ||
        ownerPassword.length > 128 || ownerPassword !== ownerPasswordConfirm ||
        accountReason.trim().length < 10 || accountReason.trim().length > 200) return
    actionLock.current = true
    setConfirmed(false)
    setBusy(true)
    setError('')
    try {
      const created = await post<VerifiedOwner>('/platform/owner-accounts', {
        email: ownerEmail.trim(), password: ownerPassword, reason: accountReason.trim(), confirmed: true
      })
      if (!validOwner(created, ownerEmail))
        throw new Error('Account creation status is uncertain.')
      setOwner(created)
      setMissingOwner(false)
      setAccountReason('')
      setAccountConfirmed(false)
      setStep(2)
    } catch (cause) {
      if (!(cause instanceof SessionExpiredError)) {
        setMissingOwner(false)
        setError((cause instanceof Error ? cause.message : 'Unable to create account.') +
          ' Use Verify Owner before creating another account.')
      }
    } finally {
      setOwnerPassword('')
      setOwnerPasswordConfirm('')
      actionLock.current = false
      setBusy(false)
    }
  }

  async function submitProvision(payload: PendingProvision, recovering: boolean) {
    if (actionLock.current || busy) return
    actionLock.current = true
    setBusy(true)
    setError('')
    try {
      // Persist before sending any write. No account passwords are included.
      savePending(storageKey, payload)
    } catch {
      setError('Unable to preserve this creation request safely. Check browser storage or recover the existing request.')
      actionLock.current = false
      setBusy(false)
      return
    }
    try {
      const created = await post<ProvisioningResult>('/platform/businesses', payload)
      if (!created || !Number.isSafeInteger(created.id) || created.id <= 0 ||
          typeof created.alreadyExists !== 'boolean' || !Number.isFinite(Date.parse(created.trialEndsAtUtc)))
        throw new Error('The server returned an incomplete business creation result.')
      clearPending(storageKey, payload)
      setCompletedPayload(payload)
      setResult(created)
    } catch (cause) {
      if (!(cause instanceof SessionExpiredError)) {
        // A conflict on a replay does not prove the original write failed.
        const uncertain = recovering || submissionUncertain || !(cause instanceof ApiResponseError) ||
          cause.status >= 500 || cause.status === 408
        if (!uncertain) {
          try { clearPending(storageKey,payload) } catch { /* Retain the original request if storage is unavailable. */ }
          if (cause instanceof ApiResponseError && cause.code === 'BUSINESS_SUBTYPE_NOT_AVAILABLE') {
            setConfirmed(false)
            setStep(0)
            setLoading(true)
            setRefresh(value => value + 1)
          }
          if (cause instanceof ApiResponseError && cause.code === 'TRIAL_DURATION_CHANGED') {
            setConfirmed(false)
            setLoading(true)
            setRefresh(value => value + 1)
          }
        }
        setSubmissionUncertain(uncertain)
        setError(cause instanceof Error ? cause.message : 'Unable to create business. Check status before retry.')
      }
    } finally { actionLock.current = false; setBusy(false) }
  }

  async function create(event: FormEvent) {
    event.preventDefault()
    if (actionLock.current || busy || !owner || !market || !canSubmit || trialDays === null) return
    await submitProvision({
      name: name.trim(), businessTypeId: typeId, businessSubtypeId: subtypeId, countryCode,
      currencyCode: currency, timeZoneId: timeZone,
      ownerEmail: owner.email, locationName: location.trim(),
      planCode: 'STARTER', requestKey: key, expectedTrialDays: trialDays
    }, submissionUncertain)
  }

  const currentType = types.find(x => x.id === typeId)
  const availableSubtypes = subtypes.filter(x => x.businessTypeId === typeId)
  const currentSubtype = availableSubtypes.find(x => x.id === subtypeId)
  const canProceedDetails = name.trim().length >= 2 && name.trim().length <= 150 &&
    types.some(x => x.id === typeId) && (currentType?.code === 'RESTAURANT' ? !!currentSubtype : (subtypeId === null || !!currentSubtype)) &&
    !!market && market.currencies.includes(currency) &&
    market.timeZones.includes(timeZone)
  const validLocation = location.trim().length >= 2 && location.trim().length <= 100
  const canSubmit = confirmed && canProceedDetails && validLocation &&
    trialDays !== null && !loading && !loadError

  if (result) return <section className="content-section provision-form" aria-labelledby="provision-result">
    <div role="status">
      <h1 id="provision-result">{result.alreadyExists ? 'Business creation confirmed' : 'Business created'}</h1>
      <p>{completedPayload?.name ?? name.trim()} · Business ID {result.id}</p>
      <p>{completedPayload?.ownerEmail ?? owner?.email} was assigned as Owner.</p>
      <p>Trial ends <time dateTime={result.trialEndsAtUtc}>{new Date(result.trialEndsAtUtc).toLocaleString(undefined, {
        timeZone: completedPayload?.timeZoneId ?? timeZone, dateStyle: 'medium', timeStyle: 'short'
      })}</time> ({completedPayload?.timeZoneId ?? timeZone}).</p>
    </div>
    <button type="button" className="btn btn-primary" autoFocus onClick={() => onCreated(result.id)}>
      View Business <ArrowRight size={16} />
    </button>
  </section>

  if (recovery.blocked) return <section className="content-section provision-form">
    <h1>Business creation recovery unavailable</h1>
    <p role="alert">Browser storage cannot be read safely. Verify any earlier creation in the Business Directory before starting another request.</p>
    <button type="button" className="btn btn-outline-secondary" onClick={onCancel}>Businesses</button>
  </section>

  if (recovery.payload) return <section className="content-section provision-form">
    <h1>Recover business creation</h1>
    <p role="status">An earlier creation request may have completed. Retry uses exactly the same details and request key.</p>
    <dl className="provision-review">
      <div><dt>Business</dt><dd>{recovery.payload.name}</dd></div>
      <div><dt>Subtype ID</dt><dd>{recovery.payload.businessSubtypeId ?? 'Not specified'}</dd></div>
      <div><dt>Owner</dt><dd>{recovery.payload.ownerEmail}</dd></div>
      <div><dt>Market</dt><dd>{recovery.payload.countryCode} · {recovery.payload.currencyCode}</dd></div>
      <div><dt>Timezone</dt><dd>{recovery.payload.timeZoneId}</dd></div>
      <div><dt>First Location</dt><dd>{recovery.payload.locationName}</dd></div>
      <div><dt>Trial</dt><dd>{recovery.payload.expectedTrialDays} days</dd></div>
    </dl>
    {error && <p role="alert">{error}</p>}
    <div className="form-footer">
      <button type="button" className="btn btn-outline-secondary" disabled={busy} onClick={onCancel}>Businesses</button>
      <button type="button" className="btn btn-primary" disabled={busy}
        onClick={() => { if (recovery.payload) void submitProvision(recovery.payload,true) }}>{busy ? 'Recovering…' : 'Retry Creation'}</button>
    </div>
  </section>

  return <div className="platform-provision">
    <div className="page-header provision-heading">
      <div>
        <button type="button" className="back-link" onClick={onCancel} disabled={busy || submissionUncertain}>
          <ArrowLeft size={16} /> Businesses
        </button>
        <h1>Create Business</h1>
        <p>Provision one independent business and assign its approved Owner.</p>
      </div>
      <span className="provision-security"><ShieldCheck size={16} /> Platform Owner · MFA protected</span>
    </div>

    <nav className="provision-steps" aria-label="Business creation progress" aria-describedby="provision-progress-help">
      <span className="visually-hidden" id="provision-progress-help">Step {step + 1} of {steps.length}: {steps[step]}</span>
      {steps.map((label, index) => <div key={label}
        className={`provision-step${index === step ? ' is-current' : ''}${index < step ? ' is-complete' : ''}`}
        aria-current={index === step ? 'step' : undefined}>
        <span className="provision-step-number">{index < step ? <CheckCircle2 size={18} /> : index + 1}</span>
        <span>{label}</span>
      </div>)}
    </nav>

    <div>
      <section className="content-section provision-form" aria-labelledby="provision-title">
        {error && <div role="alert" className="alert alert-danger">{error}</div>}
        {loadError && <div role="alert" className="alert alert-danger">{loadError}
          <button type="button" className="btn btn-sm btn-outline-danger ms-2"
            onClick={() => setRefresh(v => v + 1)}>Retry</button>
        </div>}
        {loading && <p role="status">Loading setup options…</p>}

        {step === 0 && !loading && !loadError && <>
          <div className="provision-form-intro">
            <span className="provision-intro-icon"><Building2 size={23} /></span>
            <div><h2 id="provision-title">Business Details</h2>
              <p>Use the legal/trading identity and correct operating market.</p></div>
          </div>
          <form onSubmit={event => { event.preventDefault(); if (canProceedDetails) { setError(''); setStep(1) } }}>
            <div className="form-grid">
              <div className="form-wide">
                <label className="form-label" htmlFor="provision-name">Business Name *</label>
                <input id="provision-name" className="form-control" value={name} minLength={2}
                  maxLength={150} required autoFocus placeholder="e.g. Al Noor Fashion"
                  onChange={event => setName(event.target.value)} />
              </div>
              <div>
                <label className="form-label" htmlFor="provision-type">Business Type *</label>
                <MasterLookup id="provision-type" title="Select business type" value={typeId}
                  options={types} emptyLabel="Select business type" onChange={id => {
                    setTypeId(id); setSubtypeId(null); setConfirmed(false)
                  }} />
              </div>
              <div>
                <label className="form-label" htmlFor="provision-subtype">Business Subtype {currentType?.code === 'RESTAURANT' ? '*' : '(optional)'}</label>
                <select id="provision-subtype" className="form-select" value={subtypeId ?? ''} disabled={!currentType}
                  onChange={event => { setSubtypeId(event.target.value ? Number(event.target.value) : null); setConfirmed(false) }}>
                  <option value="" disabled={currentType?.code === 'RESTAURANT'}>{currentType?.code === 'RESTAURANT' ? 'Select Food & Snacks Shop' : 'Not specified'}</option>
                  {subtypeId !== null && !currentSubtype && <option value={subtypeId} disabled>Previously selected subtype unavailable</option>}
                  {availableSubtypes.map(item => <option key={item.id} value={item.id}>{item.name}</option>)}
                </select>
                {subtypeId !== null && !currentSubtype && <small className="text-danger">Choose an available subtype or Not specified.</small>}
              </div>
              <div>
                <label className="form-label" htmlFor="provision-country">Country *</label>
                <select id="provision-country" className="form-select" value={countryCode} required
                  onChange={event => {
                    const code = event.target.value
                    const selected = markets.find(m => m.code === code)
                    setCountryCode(code)
                    setCurrency(selected?.currencies[0] ?? '')
                    setTimeZone(selected?.timeZones[0] ?? '')
                  }}>
                  <option value="">Select country</option>
                  {markets.map(item => <option key={item.code} value={item.code}>{item.name}</option>)}
                </select>
              </div>
              <div>
                <label className="form-label" htmlFor="provision-currency">Currency *</label>
                <select id="provision-currency" className="form-select" value={currency} required disabled={!market}
                  onChange={event => setCurrency(event.target.value)}>
                  {(market?.currencies ?? []).map(code => <option key={code} value={code}>{code}</option>)}
                </select>
              </div>
              <div>
                <label className="form-label" htmlFor="provision-time-zone">Timezone *</label>
                <select id="provision-time-zone" className="form-select" value={timeZone} required disabled={!market}
                  onChange={event => setTimeZone(event.target.value)}>
                  {(market?.timeZones ?? []).map(zone => <option key={zone} value={zone}>{zone}</option>)}
                </select>
              </div>
            </div>
            <div className="form-footer"><button className="btn btn-outline-secondary" type="button" onClick={onCancel}>Cancel</button>
              <button className="btn btn-primary" disabled={!canProceedDetails} type="submit">Next: Owner <ArrowRight size={16} /></button>
            </div>
          </form>
        </>}

        {step === 1 && <>
          <div className="provision-form-intro"><span className="provision-intro-icon"><UserRound size={23} /></span>
            <div><h2 id="provision-title">Owner & Access</h2>
              <p>Find an existing account or create credentials directly for the Owner.</p></div>
          </div>
          <form onSubmit={event => void verifyOwner(event)}>
            <label className="form-label" htmlFor="provision-owner">Owner Email Address *</label>
            <input id="provision-owner" type="email" className="form-control" required autoFocus
              maxLength={254} value={ownerEmail} disabled={busy}
              placeholder="owner@company.com"
              onChange={event => {
                setConfirmed(false)
                setOwnerEmail(event.target.value)
                setOwner(null)
                setMissingOwner(false)
                setOwnerPassword('')
                setOwnerPasswordConfirm('')
                setAccountReason('')
                setAccountConfirmed(false)
                setError('')
              }} />
            <p className="field-help">Email is the login ID. No invitation or email delivery is required.</p>
            {missingOwner && <div className="border rounded p-3 mt-3">
              <h3 className="h6">Create Owner account</h3>
              <label className="form-label" htmlFor="owner-password">Password (at least 12 characters)</label>
              <input id="owner-password" type="password" className="form-control mb-2" autoComplete="new-password"
                value={ownerPassword} maxLength={128} disabled={busy} onChange={event => setOwnerPassword(event.target.value)} />
              <label className="form-label" htmlFor="owner-password-confirm">Confirm password</label>
              <input id="owner-password-confirm" type="password" className="form-control mb-2" autoComplete="new-password"
                value={ownerPasswordConfirm} maxLength={128} disabled={busy} onChange={event => setOwnerPasswordConfirm(event.target.value)} />
              <label className="form-label" htmlFor="owner-account-reason">Reason (audit log)</label>
              <textarea id="owner-account-reason" className="form-control mb-2" rows={2}
                minLength={10} maxLength={200} value={accountReason} disabled={busy}
                onChange={event => setAccountReason(event.target.value)} />
              <label className="form-check">
                <input type="checkbox" className="form-check-input" checked={accountConfirmed} disabled={busy}
                  onChange={event => setAccountConfirmed(event.target.checked)} />
                I confirm this account belongs to the intended Owner.
              </label>
              <button type="button" className="btn btn-outline-primary mt-2"
                disabled={busy || !accountConfirmed || ownerPassword.length < 12 ||
                  ownerPassword !== ownerPasswordConfirm || accountReason.trim().length < 10}
                onClick={() => void createOwnerAccount()}>
                {busy ? 'Creating…' : 'Create Owner account'}
              </button>
            </div>}
            <div className="form-footer"><button className="btn btn-outline-secondary" type="button" disabled={busy}
              onClick={() => { setError(''); setStep(0) }}>Back</button>
              <button type="submit" className="btn btn-primary" disabled={busy}>
                {busy ? 'Checking…' : 'Verify Owner'} <ArrowRight size={16} />
              </button></div>
          </form>
        </>}

        {step === 2 && <>
          <div className="provision-form-intro"><span className="provision-intro-icon"><Store size={23} /></span>
            <div><h2 id="provision-title">Plan & First Location</h2>
              <p>Start with the available Starter trial. Paid plan activation requires separate verified billing.</p></div>
          </div>
          <div className="provision-plan-card" aria-label="Selected plan">
            <div><strong>Starter · Trial</strong><small>{trialDays} days from business creation</small></div>
            <span className="provision-plan-selected"><CheckCircle2 size={16} /> Selected</span>
          </div>
          <form onSubmit={event => { event.preventDefault(); if (validLocation) { setConfirmed(false); setError(''); setStep(3) } }}>
            <label className="form-label" htmlFor="provision-location">First Location Name *</label>
            <input id="provision-location" className="form-control" value={location}
              minLength={2} maxLength={100} required
              onChange={event => setLocation(event.target.value)} />
            <p className="field-help">Additional locations and usage limits remain subject to the published plan and permissions.</p>
            <div className="form-footer"><button type="button" className="btn btn-outline-secondary"
              onClick={() => { setError(''); setStep(1) }}>Back</button>
              <button type="submit" className="btn btn-primary" disabled={!validLocation}>
                Review Business <ArrowRight size={16} />
              </button>
            </div>
          </form>
        </>}

        {step === 3 && <>
          <div className="provision-form-intro"><span className="provision-intro-icon"><CheckCircle2 size={23} /></span>
            <div><h2 id="provision-title">Review & Create</h2>
              <p>Confirm details. Provisioning creates an owner membership, first location and a trial once.</p></div>
          </div>
          <dl className="provision-review">
            <div><dt>Business</dt><dd>{name.trim()}</dd></div>
            <div><dt>Type</dt><dd>{currentType?.name}</dd></div>
             <div><dt>Subtype</dt><dd>{currentSubtype?.name ?? 'Not specified'}</dd></div>
            <div><dt>Owner</dt><dd>{owner?.email} <span className="provision-verified">Approved</span></dd></div>
            <div><dt>Market</dt><dd>{market?.name} · {currency}</dd></div>
            <div><dt>Timezone</dt><dd>{timeZone}</dd></div>
            <div><dt>Plan</dt><dd>Starter · {trialDays}-day trial</dd></div>
            <div><dt>First Location</dt><dd>{location.trim()}</dd></div>
          </dl>
          <p className="provision-submit-note"><ShieldCheck size={17} /> Confirming will provision a real business and log the action in Platform Audit.</p>
          <form onSubmit={event => void create(event)}>
            <label className="provision-confirm-label">
              <input type="checkbox" className="form-check-input" checked={confirmed}
                disabled={busy || submissionUncertain || loading || !!loadError}
                onChange={event => setConfirmed(event.target.checked)} />
              <span>I have checked the business details and verified the Owner assignment.</span>
            </label>
            {submissionUncertain && <div className="alert alert-warning mt-3" role="alert">
              The previous request may have completed. Retry sends the same details and request key to recover the result safely.
            </div>}
            <div className="form-footer">
              <button type="button" className="btn btn-outline-secondary" disabled={busy || submissionUncertain}
                onClick={() => { setConfirmed(false); setError(''); setStep(2) }}>Back</button>
              <button type="submit" className="btn btn-primary" disabled={busy || !owner || !canSubmit}>
                {busy ? 'Creating business…' : submissionUncertain ? 'Retry Creation' : 'Confirm & Create Business'} <ArrowRight size={16} />
              </button>
            </div>
          </form>
        </>}
      </section>


    </div>
  </div>
}
