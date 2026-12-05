import { useEffect, useRef, useState, type FormEvent } from 'react'
import { api, post, SessionExpiredError } from './api'
import PlatformBilling from './PlatformBilling'
import { ActionButton, useActionFeedback } from './ActionFeedback'
import { BadgeCheck, CreditCard, RefreshCw } from 'lucide-react'

interface PlanDraft {
  id: number
  revision: number
  currencyCode: string | null
  monthlyPrice: number | null
  quarterlyPrice: number | null
  yearlyPrice: number | null
  maxLocations: number | null
  maxUsers: number | null
  maxProducts: number | null
  updatedAtUtc: string
}

interface PublishedVersion {
  id: number
  version: number
  sourceDraftRevision: number
  currencyCode: string
  monthlyPrice: number
  quarterlyPrice: number
  yearlyPrice: number
  maxLocations: number | null
  maxUsers: number | null
  maxProducts: number | null
  publishedAtUtc: string
}

interface Plan {
  code: string
  name: string
  isPublic: boolean
  assignedBusinesses: number
  pricingConfigured: boolean
  draft: PlanDraft | null
  published: PublishedVersion | null
}

interface PlanResponse {
  items: Plan[]
  unknownPlanAssignments: number
}

interface DraftForm {
  currencyCode: string
  monthlyPrice: string
  quarterlyPrice: string
  yearlyPrice: string
  maxLocations: string
  maxUsers: string
  maxProducts: string
  reason: string
}

function formFromDraft(draft: PlanDraft | null): DraftForm {
  return {
    currencyCode: draft?.currencyCode ?? '',
    monthlyPrice: draft?.monthlyPrice?.toString() ?? '',
    quarterlyPrice: draft?.quarterlyPrice?.toString() ?? '',
    yearlyPrice: draft?.yearlyPrice?.toString() ?? '',
    maxLocations: draft?.maxLocations?.toString() ?? '',
    maxUsers: draft?.maxUsers?.toString() ?? '',
    maxProducts: draft?.maxProducts?.toString() ?? '',
    reason: ''
  }
}

function planMoney(amount: number | null, currency: string | null): string {
  if (amount === null || !currency) return 'Not configured'
  try { return new Intl.NumberFormat('en-IN', { style: 'currency', currency, maximumFractionDigits: 2 }).format(amount) }
  catch { return `${currency} ${amount.toFixed(2)}` }
}

function numberOrNull(value: string): number | null {
  return value.trim() === '' ? null : Number(value)
}

export default function PlatformPlans({ business, onChooseBusiness }: { business: { id: number; name: string } | null; onChooseBusiness: () => void }) {
  const { run } = useActionFeedback()
  const [activeTab, setActiveTab] = useState<'catalog' | 'billing'>(business ? 'billing' : 'catalog')
  const [data, setData] = useState<PlanResponse | null>(null)
  const [loading, setLoading] = useState(true)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [reload, setReload] = useState(0)
  const [editing, setEditing] = useState<Plan | null>(null)
  const [publishing, setPublishing] = useState<Plan | null>(null)
  const [publishReason, setPublishReason] = useState('')
  const [form, setForm] = useState<DraftForm>(formFromDraft(null))
  const actionSection = useRef<HTMLElement | null>(null)

  useEffect(() => {
    if (editing || publishing) actionSection.current?.scrollIntoView({ behavior: 'smooth', block: 'start' })
  }, [editing, publishing])

  useEffect(() => {
    if (activeTab !== 'catalog') { setLoading(false); return }
    const controller = new AbortController()
    setLoading(true)
    setError('')
    queueMicrotask(async () => {
      if (controller.signal.aborted) return
      try {
        const result = await api<PlanResponse>('/platform/plans', { signal: controller.signal })
        if (!controller.signal.aborted) setData(result)
      } catch (cause) {
        if (controller.signal.aborted || cause instanceof SessionExpiredError) return
        setData(null)
        setError('Unable to load subscription plans.')
      } finally {
        if (!controller.signal.aborted) setLoading(false)
      }
    })
    return () => controller.abort()
  }, [activeTab, reload])

  function openDraft(plan: Plan) {
    setPublishing(null)
    setEditing(plan)
    setForm(formFromDraft(plan.draft))
    setError('')
  }

  function openPublish(plan: Plan) {
    setEditing(null)
    setPublishing(plan)
    setPublishReason('')
    setError('')
  }

  async function publishPlan(event: FormEvent) {
    event.preventDefault()
    if (!publishing?.draft || !publishing.isPublic || busy) return
    setBusy(true)
    setError('')
    try {
      await run(`Publishing ${publishing.name} plan…`,
        (result: { version: number; auditId: number }) =>
          `${publishing.name} catalog version ${result.version} published. Audit #${result.auditId} recorded.`,
        () => post<{ version: number; auditId: number }>(
          `/platform/plans/${publishing.code}/publish`, {
            expectedDraftRevision: publishing.draft!.revision,
            expectedPublishedVersion: publishing.published?.version ?? 0,
            reason: publishReason.trim()
          }))
      setPublishing(null)
      setPublishReason('')
      setReload(value => value + 1)
    } catch {
      // Shared popup reports the server result; retain publication form.
    } finally {
      setBusy(false)
    }
  }

  function missingPublicationFields(draft: Pick<PlanDraft, 'currencyCode' | 'monthlyPrice' |
    'quarterlyPrice' | 'yearlyPrice' | 'maxLocations' | 'maxUsers' | 'maxProducts'>) {
    const missing: string[] = []
    if (!draft.currencyCode || !/^[A-Z]{3}$/.test(draft.currencyCode)) missing.push('Currency')
    for (const [label, value] of [['Monthly price', draft.monthlyPrice],
      ['Quarterly price', draft.quarterlyPrice], ['Yearly price', draft.yearlyPrice]] as const)
      if (value === null || !Number.isFinite(value) || value <= 0 || value > 99999999)
        missing.push(label)
    for (const [label, value, max] of [['Max locations', draft.maxLocations, 1000],
      ['Max users', draft.maxUsers, 10000], ['Max products', draft.maxProducts, 1000000]] as const)
      if (value === null || !Number.isInteger(value) || value < 1 || value > max)
        missing.push(label)
    return missing
  }

  function publicationBlock(plan: Plan): string {
    if (!plan.isPublic) return 'Custom plan — public publication restricted.'
    if (!plan.draft) return 'Save a draft first.'
    const missing = missingPublicationFields(plan.draft)
    if (missing.length) return 'Complete: ' + missing.join(', ')
    if (plan.draft.revision === plan.published?.sourceDraftRevision)
      return 'Already published. Save a new revision to publish again.'
    return ''
  }

  function isPublishable(plan: Plan) { return publicationBlock(plan) === '' }

  const formTerms = {
    currencyCode: form.currencyCode.trim().toUpperCase() || null,
    monthlyPrice: numberOrNull(form.monthlyPrice),
    quarterlyPrice: numberOrNull(form.quarterlyPrice),
    yearlyPrice: numberOrNull(form.yearlyPrice),
    maxLocations: numberOrNull(form.maxLocations),
    maxUsers: numberOrNull(form.maxUsers),
    maxProducts: numberOrNull(form.maxProducts)
  }
  const formMissing = missingPublicationFields(formTerms)
  const validDraftReason = form.reason.trim().length >= 10 && form.reason.trim().length <= 200

  function update(field: keyof DraftForm, value: string) {
    setForm(current => ({ ...current, [field]: value }))
  }

  async function saveDraft(event: FormEvent) {
    event.preventDefault()
    if (!editing || busy) return
    const reviewPublish = (event.nativeEvent as SubmitEvent).submitter?.getAttribute('value') === 'review-publish'
    if (reviewPublish && (!editing.isPublic || formMissing.length || !validDraftReason)) return
    setBusy(true)
    setError('')
    try {
      const result = await run(`Saving ${editing.name} draft…`,
        (result: { revision: number; auditId: number }) =>
          `${editing.name} draft v${result.revision} saved. Audit #${result.auditId} recorded.`,
        () => post<{ revision: number; auditId: number }>(
          `/platform/plans/${editing.code}/draft`, {
            expectedRevision: editing.draft?.revision ?? 0,
            ...formTerms,
            reason: form.reason.trim()
          }))
      setEditing(null)
      if (reviewPublish) {
        try {
          const latest = await api<PlanResponse>('/platform/plans')
          setData(latest)
          const saved = latest.items.find(plan => plan.code === editing.code)
          if (saved?.draft?.revision === result.revision && isPublishable(saved)) {
            openPublish(saved)
          } else {
            setError('Draft saved. Review the latest plan before publishing.')
          }
        } catch (cause) {
          setData(null)
          if (!(cause instanceof SessionExpiredError))
            setError('Draft saved, but publication readiness could not be verified. Refresh the catalog.')
        }
      } else {
        setReload(value => value + 1)
      }
    } catch (cause) {
      if (!(cause instanceof SessionExpiredError))
        setError(cause instanceof Error ? cause.message : 'Unable to save plan. Review the fields and retry.')
      // Retain the unsaved draft.
    } finally {
      setBusy(false)
    }
  }

  return <>
    <div className="page-header">
      <div><span className="platform-kicker">PLATFORM MANAGEMENT</span><h1>Plans & Billing</h1>
        <p>Review real plan prices, publish audited versions and prepare internal billing drafts.</p>
      </div>
      {activeTab === 'catalog' && !editing && !publishing && <button type="button" className="btn btn-outline-secondary btn-sm"
        disabled={loading || busy} onClick={() => setReload(value => value + 1)}><RefreshCw size={15} /> Refresh</button>}
    </div>
    {error && <div className="alert alert-danger" role="alert">{error}
      {!editing && !publishing && <button type="button" className="btn btn-outline-secondary btn-sm ms-2"
        onClick={() => setReload(value => value + 1)}>Retry</button>}
    </div>}
    <div className="platform-preview-tabs platform-plan-tabs" role="tablist" aria-label="Plans and billing">
      <button type="button" role="tab" disabled={busy || !!editing || !!publishing} aria-selected={activeTab === 'catalog'}
        className={activeTab === 'catalog' ? 'is-active' : ''}
        onClick={() => { setEditing(null); setPublishing(null); setActiveTab('catalog') }}><BadgeCheck size={17} /> Plan Catalog</button>
      <button type="button" role="tab" disabled={busy || !!editing || !!publishing} aria-selected={activeTab === 'billing'}
        className={activeTab === 'billing' ? 'is-active' : ''}
        onClick={() => { setEditing(null); setPublishing(null); setActiveTab('billing') }}>
        <CreditCard size={17} /> Billing Drafts
      </button>
    </div>
    {activeTab === 'billing' ? <PlatformBilling business={business} onChooseBusiness={onChooseBusiness} /> : <>
    {!editing && !publishing && <section className="content-section platform-plans-section">
      <div className="platform-plans-intro">
        <div><h2>Subscription Plans</h2>
          <p>Published prices, assigned-business counts and catalog versions.</p></div>
        {data && !loading && <span className="platform-data-tag">{data.items.length} plan types</span>}
      </div>
      <p className="small text-secondary mb-3">User and product limits apply to the assigned paid plan version. Branch limits are recorded only; additional branch creation is not currently available. Trial limits are unchanged.</p>
      {loading ? <div className="platform-directory-loading" role="status">
        <span className="spinner-border spinner-border-sm" aria-hidden="true" /> Loading subscription plans…
      </div> : data && <>
        <div className="table-responsive">
          <table className="table platform-table align-middle">
            <thead><tr><th>Plan</th><th>Actions</th><th>Visibility</th><th>Businesses</th>
              <th>Monthly price</th><th>Configured limits (locations / users / products)</th>
              <th>Draft</th><th>Published Catalog</th></tr></thead>
            <tbody>{data.items.map(plan => <tr key={plan.code}>
              <td><strong>{plan.name}</strong>
                <small className="d-block text-secondary">{plan.code}</small></td>
              <td className="text-nowrap">
                <div className="d-flex justify-content-start gap-2 flex-wrap">
                  <button className="btn btn-outline-primary btn-sm" type="button"
                    disabled={busy} onClick={() => openDraft(plan)} aria-label={`Edit ${plan.name} plan`}>Edit Plan</button>
                  {plan.isPublic && <button className="btn btn-primary btn-sm" type="button"
                    disabled={busy || !isPublishable(plan)}
                    title={isPublishable(plan) ? 'Review publication terms'
                      : 'Complete draft prices/limits or create a new revision first'}
                    onClick={() => openPublish(plan)}>Publish</button>}
                </div>
                {publicationBlock(plan) && <small className="d-block text-secondary text-wrap mt-1">
                  {publicationBlock(plan)}
                </small>}
              </td>
              <td>{plan.isPublic ? 'Public plan' : 'Custom / Contact Sales'}</td>
              <td>{plan.assignedBusinesses.toLocaleString()}</td>
              <td className="text-nowrap">{planMoney(plan.published?.monthlyPrice ?? null, plan.published?.currencyCode ?? null)}</td>
              <td>{plan.published?.maxLocations ?? '—'} / {plan.published?.maxUsers ?? '—'} / {plan.published?.maxProducts ?? '—'}</td>
              <td>{plan.draft ? `Draft v${plan.draft.revision}` : 'Not created'}</td>
              <td>{plan.published ? `Version ${plan.published.version}` : 'Not published'}</td>

            </tr>)}</tbody>
          </table>
        </div>
        {data.unknownPlanAssignments > 0 && <div className="alert alert-warning">
          {data.unknownPlanAssignments} businesses have plan codes outside this catalog.
        </div>}
      </>}
    </section>}

    {publishing?.draft && <section ref={actionSection} className="content-section mt-3 platform-plan-action-panel" aria-label="Publish plan">
      <h2>Publish {publishing.name} — Version {(publishing.published?.version ?? 0) + 1}</h2>
      <p className="small text-secondary">
        Review draft v{publishing.draft.revision}. Publication freezes these terms as a new
        catalog version. Existing paid validity and prepared billing drafts remain unchanged.
        New billing drafts use the latest published version for the business's plan code, provided its currency matches.
      </p>
      <dl className="detail-list">
        <div><dt>Currency</dt><dd>{publishing.draft.currencyCode}</dd></div>
        <div><dt>Monthly</dt><dd>{publishing.draft.currencyCode} {publishing.draft.monthlyPrice}</dd></div>
        <div><dt>Quarterly</dt><dd>{publishing.draft.currencyCode} {publishing.draft.quarterlyPrice}</dd></div>
        <div><dt>Yearly</dt><dd>{publishing.draft.currencyCode} {publishing.draft.yearlyPrice}</dd></div>
        <div><dt>Max locations</dt><dd>{publishing.draft.maxLocations}</dd></div>
        <div><dt>Max users</dt><dd>{publishing.draft.maxUsers}</dd></div>
        <div><dt>Max products</dt><dd>{publishing.draft.maxProducts}</dd></div>
        <div><dt>Previous catalog version</dt>
          <dd>{publishing.published?.version ?? 'None'}</dd></div>
      </dl>
      <form onSubmit={event => void publishPlan(event)} className="mt-3">
        <label className="form-label" htmlFor="publish-reason">Approval reason</label>
        <textarea id="publish-reason" className="form-control" rows={3} disabled={busy}
          minLength={10} maxLength={200} required value={publishReason}
          onChange={event => setPublishReason(event.target.value)}
          placeholder="Confirm the commercial approval for these published terms" />
        <p className="small text-secondary mt-2">
          Publishing is recorded in Security &amp; Audit. No checkout, payment capture,
          paid activation or module entitlement is enabled by this action. Existing paid plan limits remain tied to their assigned version.
        </p>
        <div className="form-footer">
          <button type="button" className="btn btn-outline-secondary" disabled={busy}
            onClick={() => { setPublishing(null); setError('') }}>Cancel</button>
          <ActionButton busy={busy} busyLabel="Publishing…" disabled={publishReason.trim().length < 10}>
            Confirm Catalog Publication
          </ActionButton>
        </div>
      </form>
    </section>}



    {editing && <section ref={actionSection} className="content-section mt-3 platform-plan-action-panel" aria-label="Edit plan draft">
      <h2>{editing.name} — Draft Configuration</h2>
      <p className="small text-secondary">
        {editing.draft ? `Editing draft v${editing.draft.revision}.` : 'New draft.'}
        {' '}Edit the prices and limits below, then save the draft.
        {!editing.isPublic && ' Enterprise supports draft editing; public catalog publication is not available for this custom plan.'}
      </p>
      <form onSubmit={event => void saveDraft(event)}>
        <div className="form-grid">
          <div><label className="form-label" htmlFor="draft-currency">Currency (ISO code)</label>
            <input id="draft-currency" className="form-control" maxLength={3} disabled={busy}
              value={form.currencyCode} onChange={event =>
                update('currencyCode', event.target.value.toUpperCase())}
              placeholder="INR" />
            <small className="text-secondary">Required when entering any price (e.g. INR).</small></div>
          {([
            ['monthlyPrice', 'Monthly price'],
            ['quarterlyPrice', 'Quarterly price'],
            ['yearlyPrice', 'Yearly price']
          ] as const).map(([field, label]) => <div key={field}>
            <label className="form-label" htmlFor={field}>{label}</label>
            <input id={field} className="form-control" type="number" min={0} disabled={busy}
              max={99999999} step="0.01" value={form[field]}
              onChange={event => update(field, event.target.value)}
              placeholder="Not set" />
          </div>)}
          {([
            ['maxLocations', 'Max locations'],
            ['maxUsers', 'Max users'],
            ['maxProducts', 'Max products']
          ] as const).map(([field, label]) => <div key={field}>
            <label className="form-label" htmlFor={field}>{label}</label>
            <input id={field} className="form-control" type="number" min={1} disabled={busy}
              max={field === 'maxLocations' ? 1000 : field === 'maxUsers' ? 10000 : 1000000}
              step={1} value={form[field]}
              onChange={event => update(field, event.target.value)}
              placeholder="Not set" />
          </div>)}
          <div className="form-wide">
            <label className="form-label" htmlFor="draft-reason">Reason for change *</label>
            <textarea id="draft-reason" className="form-control" rows={3} disabled={busy}
              minLength={10} maxLength={200} required value={form.reason}
              onChange={event => update('reason', event.target.value)}
              placeholder="Explain the reason for this draft revision" />
            <small className="text-secondary">Required for audit: 10–200 characters. {Math.min(form.reason.trim().length, 200)}/200</small>
          </div>
        </div>
        <p className="small text-secondary mt-3">
          Saving creates a new draft revision and audit record, not a live plan change.
          User and product limits are enforced using assigned paid versions, not drafts. Branch limits are configuration only.
        </p>
        {editing.isPublic && formMissing.length > 0 && <p className="small text-secondary">
          Before publishing, complete: {formMissing.join(', ')}. Prices must be positive.
        </p>}
        <div className="form-footer">
          <button type="button" className="btn btn-outline-secondary"
            disabled={busy} onClick={() => { setEditing(null); setError('') }}>Cancel</button>
          <ActionButton busy={busy} disabled={!validDraftReason ||
            ([form.monthlyPrice, form.quarterlyPrice, form.yearlyPrice].some(value => value.trim() !== '') &&
              !/^[A-Z]{3}$/.test(form.currencyCode.trim()))}>
            Save Draft
          </ActionButton>
          {editing.isPublic && <ActionButton busy={busy} value="review-publish"
            disabled={!validDraftReason || formMissing.length > 0}>Save &amp; Review Publish</ActionButton>}
        </div>
      </form>
    </section>}
    </>}
  </>
}
