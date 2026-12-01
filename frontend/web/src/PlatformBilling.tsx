import { useEffect, useLayoutEffect, useRef, useState, type FormEvent } from 'react'
import { api, operationKey, post, SessionExpiredError } from './api'

interface BillingPreview {
  businessId: number
  businessName: string
  planCode: string
  publishedPlanVersionId: number
  version: number
  billingCycle: string
  periodStartDate: string
  periodEndDate: string
  currencyCode: string
  amount: number
}

interface BillingDraft {
  id: number
  businessId: number
  businessName: string
  publishedPlanVersionId: number
  planCode: string
  billingCycle: string
  periodStartDate: string | null
  periodEndDate: string | null
  currencyCode: string
  amount: number
  createdAtUtc: string
  status: string
  paymentRequestId: number | null
  paymentStatus: string | null
}

interface PaymentRequest {
  id: number
  billingDraftId: number
  businessId: number
  businessName: string
  currencyCode: string
  amount: number
  status: string
}

interface PaymentPage {
  items: PaymentRequest[]
  total: number
  page: number
  pageSize: number
}

interface ReconciliationRow {
  id: number
  paymentRequestId: number
  providerPaymentId: string | null
  paymentMethod?: 'Cash' | 'Razorpay'
  cashReceiptReference?: string | null
  businessId: number
  businessName: string
  amount: number
  currencyCode: string
  refundedAmount: number
  netAmount: number
  activationStatus: string
}

interface PendingGatewayOrder {
  id: number
  businessId: number
  businessName: string
  amount: number
  currencyCode: string
  status: string
}

interface ReconciliationPage {
  items: ReconciliationRow[]
  total: number
  page: number
  pageSize: number
  unresolvedOrders: PendingGatewayOrder[]
}

interface BillingPage {
  items: BillingDraft[]
  total: number
  page: number
  pageSize: number
}

function paymentStatusLabel(status: string | null): string {
  switch (status) {
    case 'AwaitingGateway': return 'Awaiting checkout'
    case 'CreatingOrder': return 'Creating gateway order'
    case 'OrderCreated': return 'Awaiting customer payment'
    case 'OrderUncertain': return 'Gateway reconciliation required'
    case 'Captured': return 'Captured — verified'
    case 'CapturedReview': return 'Captured — needs review'
    case 'CashCaptured': return 'Cash received — recorded'
    case 'CashReview': return 'Cash received — needs review'
    default: return status ? `Status: ${status}` : 'Payment not requested'
  }
}

function money(amount: number, currency: string) {
  return new Intl.NumberFormat('en-IN', {
    style: 'currency',
    currency,
    minimumFractionDigits: 2
  }).format(amount)
}

// Each register owns its request lifecycle; paging one never reloads the others.
function readRegister<T>(path: string, setResult: (result: T | null) => void,
  setError: (error: string) => void, done?: () => void) {
  const controller = new AbortController()
  setResult(null)
  setError('')
  queueMicrotask(async () => {
    if (controller.signal.aborted) return
    try {
      const result = await api<T>(path, { signal: controller.signal })
      if (!controller.signal.aborted) setResult(result)
    } catch (cause) {
      if (!controller.signal.aborted && !(cause instanceof SessionExpiredError))
        setError('Unable to load records. Refresh to retry.')
    } finally {
      if (!controller.signal.aborted) done?.()
    }
  })
  return () => controller.abort()
}

export default function PlatformBilling({ business, onChooseBusiness }: { business: { id: number; name: string } | null; onChooseBusiness: () => void }) {
  const businessId = business?.id
  const businessIdRef = useRef(businessId)
  businessIdRef.current = businessId
  const previewGeneration = useRef(0)
  const [cycle, setCycle] = useState('Monthly')
  const [periodStart, setPeriodStart] = useState(() => {
    const today = new Date()
    return `${today.getFullYear()}-${String(today.getMonth() + 1).padStart(2, '0')}-${String(today.getDate()).padStart(2, '0')}`
  })
  const [reason, setReason] = useState('')
  const [preview, setPreview] = useState<BillingPreview | null>(null)
  const [requestKey, setRequestKey] = useState('')
  const [collectionMode, setCollectionMode] = useState<'online' | 'cash' | 'draft'>('online')
  const [collectionStarted, setCollectionStarted] = useState(false)
  const [historyTab, setHistoryTab] = useState<'billing' | 'payments' | 'reconciliation'>('billing')
  const [page, setPage] = useState(1)
  const [paymentPage, setPaymentPage] = useState(1)
  const [reconciliationPage, setReconciliationPage] = useState(1)
  const [reload, setReload] = useState(0)
  const [records, setRecords] = useState<BillingPage | null>(null)
  const [payments, setPayments] = useState<PaymentPage | null>(null)
  const [reconciliation, setReconciliation] = useState<ReconciliationPage | null>(null)
  const [reconcileRequestId, setReconcileRequestId] = useState<number | null>(null)
  const [reconcileOrderId, setReconcileOrderId] = useState('')
  const [reconcileReason, setReconcileReason] = useState('')
  const [selectedDraftId, setSelectedDraftId] = useState<number | null>(null)
  const [cashRequest, setCashRequest] = useState<PaymentRequest | null>(null)
  const [cashReference, setCashReference] = useState('')
  const [cashAmount, setCashAmount] = useState('')
  const [cashReason, setCashReason] = useState('')
  const [paymentReason, setPaymentReason] = useState('')
  const [paymentKey, setPaymentKey] = useState('')
  const [loading, setLoading] = useState(true)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [draftLoadError, setDraftLoadError] = useState('')
  const [paymentLoadError, setPaymentLoadError] = useState('')
  const [reconciliationLoadError, setReconciliationLoadError] = useState('')
  const actionDialog = useRef<HTMLDialogElement>(null)
  const actionOpen = preview !== null || selectedDraftId !== null || reconcileRequestId !== null || cashRequest !== null

  useLayoutEffect(() => {
    if (!actionOpen) return
    const dialog = actionDialog.current
    if (!dialog) return
    dialog.showModal()
    dialog.querySelector<HTMLElement>('input, textarea')?.focus()
    return () => { dialog.close() }
  }, [actionOpen])

  useEffect(() => {
    // A business switch must discard unsubmitted terms from the previous tenant.
    previewGeneration.current++
    setPreview(null)
    setRequestKey('')
    setCollectionMode('online')
    setCollectionStarted(false)
    setReason('')
    setSelectedDraftId(null)
    setCashRequest(null)
    setPaymentReason('')
    setPaymentKey('')
    setReconcileRequestId(null)
    setReconcileOrderId('')
    setReconcileReason('')
    setBusy(false)
    setError('')
    setNotice('')
  }, [businessId])

  // The selected history register is the only one loaded. Hidden registers
  // cannot generate requests on entry, refresh, or payment confirmation.
  useEffect(() => {
    if (historyTab !== 'billing') { setLoading(false); return }
    setLoading(true)
    return readRegister<BillingPage>(`/platform/billing/drafts?page=${page}`,
      setRecords, setDraftLoadError, () => setLoading(false))
  }, [historyTab, page, reload])

  useEffect(() => {
    if (historyTab !== 'payments') return
    return readRegister<PaymentPage>(`/platform/billing/payment-requests?page=${paymentPage}`,
      setPayments, setPaymentLoadError)
  }, [historyTab, paymentPage, reload])

  useEffect(() => {
    if (historyTab !== 'reconciliation') return
    return readRegister<ReconciliationPage>(`/platform/billing/reconciliation?page=${reconciliationPage}`,
      setReconciliation, setReconciliationLoadError)
  }, [historyTab, reconciliationPage, reload])

  function clearPreview() {
    previewGeneration.current++
    setPreview(null)
    setRequestKey('')
    setCollectionStarted(false)
    setNotice('')
  }

  function cancelAction() {
    if (busy) return
    actionDialog.current?.close()
    clearPreview()
    setReason('')
    setSelectedDraftId(null)
    setCashRequest(null)
    setPaymentReason('')
    setPaymentKey('')
    setReconcileRequestId(null)
    setReconcileOrderId('')
    setReconcileReason('')
    setError('')
  }

  async function loadPreview(event: FormEvent) {
    event.preventDefault()
    if (!businessId || busy) return
    setError('')
    setNotice('')
    setPreview(null)
    if (!/^\d{4}-\d{2}-\d{2}$/.test(periodStart)) {
      setError('Choose a valid billing period start date.')
      return
    }
    const expectedBusinessId = businessId
    const generation = ++previewGeneration.current
    setBusy(true)
    try {
      const result = await api<BillingPreview>(
        `/platform/billing/businesses/${Number(expectedBusinessId)}/preview?cycle=${cycle}&periodStartDate=${periodStart}`)
      if (generation !== previewGeneration.current ||
          businessIdRef.current !== expectedBusinessId) return
      setPreview(result)
      setRequestKey(operationKey())
      setCollectionMode('online')
      setCollectionStarted(false)
      setCashReference('')
      setReason('')
    } catch (cause) {
      if (generation === previewGeneration.current &&
          businessIdRef.current === expectedBusinessId && !(cause instanceof SessionExpiredError))
        setError(cause instanceof Error ? cause.message : 'Unable to preview billing terms.')
    } finally {
      if (generation === previewGeneration.current &&
          businessIdRef.current === expectedBusinessId) setBusy(false)
    }
  }

  async function createDraft(event: FormEvent) {
    event.preventDefault()
    if (!preview || !requestKey || busy || reason.trim().length < 10 ||
      (collectionMode === 'cash' && cashReference.trim().length < 3)) return
    setBusy(true)
    setCollectionStarted(true)
    setError('')
    let completedStep = ''
    try {
      const result = await post<{ id: number; alreadyExists: boolean }>('/platform/billing/drafts', {
        businessId: preview.businessId,
        expectedPlanVersionId: preview.publishedPlanVersionId,
        billingCycle: preview.billingCycle,
        periodStartDate: preview.periodStartDate,
        requestKey,
        reason: reason.trim()
      })
      completedStep = `Billing draft #${result.id} saved.`
      if (collectionMode === 'draft') {
        setNotice(`${completedStep} No payment or invoice posted.`)
      } else {
        // Both existing write endpoints are idempotent with this stable key.
        // A retry after a lost response resumes the same draft and request.
        const prepared = await post<{ id: number; alreadyExists: boolean; status: string }>(
          `/platform/billing/drafts/${result.id}/payment-requests`, {
            requestKey, reason: reason.trim()
          })
        completedStep = `Payment request #${prepared.id} saved.`
        if (collectionMode === 'cash') {
          const receipt = await post<{ id: number; status: string; alreadyExists: boolean }>(
            `/platform/billing/payment-requests/${prepared.id}/record-cash`, {
              amount: preview.amount, receiptReference: cashReference.trim(), reason: reason.trim()
            })
          setNotice(`Cash receipt #${receipt.id} recorded. ${paymentStatusLabel(receipt.status)}.`)
        } else {
          setNotice(`Payment request #${prepared.id} — ${paymentStatusLabel(prepared.status)}. No new money collected by preparation.`)
        }
      }
      setPreview(null)
      setRequestKey('')
      setCollectionStarted(false)
      setReason('')
      setReload(value => value + 1)
      setPage(1)
    } catch (cause) {
      if (!(cause instanceof SessionExpiredError)) {
        const message = cause instanceof Error ? cause.message : 'Unable to finish subscription payment.'
        setError([completedStep, message, 'Retry here with the same details, or close and refresh the existing billing records.'].filter(Boolean).join(' '))
        setReload(value => value + 1)
      }
    } finally {
      setBusy(false)
    }
  }

  function selectDraft(id: number) {
    setSelectedDraftId(id)
    setPaymentReason('')
    setPaymentKey(operationKey())
    setError('')
    setNotice('')
  }

  async function preparePayment(event: FormEvent) {
    event.preventDefault()
    if (!selectedDraftId || !paymentKey || busy) return
    setBusy(true)
    setError('')
    try {
      const result = await post<{ id: number; alreadyExists: boolean }>(
        `/platform/billing/drafts/${selectedDraftId}/payment-requests`, {
          requestKey: paymentKey,
          reason: paymentReason.trim()
        })
      setNotice(`Payment request #${result.id} ${result.alreadyExists ? 'already exists' : 'prepared'}. No money has been collected.`)
      setSelectedDraftId(null)
      setPaymentKey('')
      setPaymentReason('')
      setReload(value => value + 1)
    } catch (cause) {
      if (!(cause instanceof SessionExpiredError))
        setError(cause instanceof Error ? cause.message : 'Unable to prepare payment request.')
    } finally {
      setBusy(false)
    }
  }

  function openCash(item: PaymentRequest) {
    setCashRequest(item)
    setCashReference('')
    setCashAmount(item.amount.toFixed(2))
    setCashReason('')
    setError('')
    setNotice('')
  }

  async function recordCash(event: FormEvent) {
    event.preventDefault()
    if (!cashRequest || busy || Number(cashAmount) !== cashRequest.amount ||
      cashReference.trim().length < 3 || cashReason.trim().length < 10) return
    setBusy(true)
    setError('')
    try {
      const result = await post<{ id: number; status: string; alreadyExists: boolean }>(
        `/platform/billing/payment-requests/${cashRequest.id}/record-cash`, {
          amount: Number(cashAmount), receiptReference: cashReference.trim(), reason: cashReason.trim()
        })
      setNotice(`Cash receipt #${result.id} recorded. ${paymentStatusLabel(result.status)}.`)
      setCashRequest(null)
      setReload(value => value + 1)
    } catch (cause) {
      if (!(cause instanceof SessionExpiredError))
        setError(cause instanceof Error ? cause.message : 'Cash recording failed. Check the existing receipt before retrying.')
    } finally { setBusy(false) }
  }

  async function reconcileOrder(event: FormEvent) {
    event.preventDefault()
    if (!reconcileRequestId || !reconcileOrderId.trim() || busy) return
    setBusy(true)
    setError('')
    try {
      await post(`/platform/billing/payment-requests/${reconcileRequestId}/reconcile-order`, {
        orderId: reconcileOrderId.trim(),
        reason: reconcileReason.trim()
      })
      setNotice(`Order verified and linked to request #${reconcileRequestId}. No money was collected by this action.`)
      setReconcileRequestId(null)
      setReconcileOrderId('')
      setReconcileReason('')
      setReload(value => value + 1)
    } catch (cause) {
      if (!(cause instanceof SessionExpiredError))
        setError(cause instanceof Error ? cause.message : 'Unable to reconcile order.')
    } finally {
      setBusy(false)
    }
  }

  return <>
    <section className="content-section">
      <h2>Subscription Payment</h2>
      <p className="text-secondary small">Choose business, period and payment method.</p>
      {notice && <div className="alert alert-success" role="status">{notice}</div>}
      {!actionOpen && error && <div className="alert alert-danger" role="alert">{error}</div>}
      <form onSubmit={event => void loadPreview(event)}>
        <div className="row g-3 align-items-end">
          <div className="col-12 col-sm-4">
            <label className="form-label d-block mb-1">Business</label>
            <p className="mb-1">{business?.name ?? 'No business selected'}</p>
            <button className="btn btn-outline-secondary" type="button" disabled={busy} onClick={onChooseBusiness}>
              {business ? 'Change' : 'Select Business'}</button>
          </div>
          <div className="col-12 col-sm-3">
            <label className="form-label" htmlFor="billing-cycle">Billing cycle</label>
            <select id="billing-cycle" className="form-select" value={cycle} disabled={busy}
              onChange={event => { setCycle(event.target.value); clearPreview() }}>
              <option value="Monthly">Monthly</option>
              <option value="Quarterly">Quarterly</option>
              <option value="Yearly">Yearly</option>
            </select>
          </div>
          <div className="col-12 col-sm-3">
            <label className="form-label" htmlFor="billing-period">Period starts</label>
            <input id="billing-period" className="form-control" type="date" required disabled={busy}
              value={periodStart} onChange={event => {
                setPeriodStart(event.target.value)
                clearPreview()
              }} />
          </div>
          <div className="col-12 col-sm-2">
            <button className="btn btn-outline-primary w-100" type="submit" disabled={busy || !businessId}>
              {busy ? 'Loading…' : 'Continue'}
            </button>
          </div>
        </div>
      </form>

    </section>

    <div className="platform-preview-tabs mt-3" role="group" aria-label="Subscription history">
      {([['billing', 'Billing History'], ['payments', 'Payment Requests'],
        ['reconciliation', 'Reconciliation']] as const).map(([key, label]) =>
        <button type="button" key={key} className={historyTab === key ? 'is-active' : ''}
          aria-pressed={historyTab === key} disabled={busy || actionOpen}
          onClick={() => setHistoryTab(key)}>{label}</button>)}
    </div>
    {historyTab === 'billing' && <section className="content-section mt-2">
      <div className="d-flex align-items-center justify-content-between gap-2 flex-wrap mb-3">
        <h2 className="mb-0">Billing Draft History</h2>
        <button type="button" className="btn btn-outline-secondary btn-sm"
          disabled={loading || busy} onClick={() => setReload(value => value + 1)}>
          Refresh
        </button>
      </div>
      {draftLoadError ? <p role="alert" className="text-danger">{draftLoadError}</p> : loading ? <p role="status" className="text-secondary">Loading billing drafts…</p>
        : records?.total === 0 ? <p className="text-secondary">
            No billing drafts have been created.
          </p>
          : records && <>
            <div className="table-responsive">
              <table className="table platform-table align-middle">
                <thead><tr><th>Draft ID</th><th>Business</th><th>Plan / Cycle</th>
                  <th>Period</th><th>Amount</th><th>Status</th><th>Action</th></tr></thead>
                <tbody>{records.items.map(item => <tr key={item.id}>
                  <td>#{item.id}<small className="d-block text-secondary">{new Date(item.createdAtUtc).toLocaleDateString()}</small></td>
                  <td><strong>{item.businessName}</strong>
                    <small className="d-block text-secondary">#{item.businessId}</small></td>
                  <td>{item.planCode} · {item.billingCycle}</td>
                  <td>{item.periodStartDate && item.periodEndDate
                    ? `${item.periodStartDate} – ${item.periodEndDate} (exclusive)`
                    : 'Not recorded (older draft)'}</td>
                  <td>{money(item.amount, item.currencyCode)}</td>
                  <td><span className="text-secondary">{paymentStatusLabel(item.paymentStatus)}</span>
                    {item.paymentRequestId !== null &&
                      <small className="d-block text-secondary">Request #{item.paymentRequestId}</small>}
                  </td>
                  <td>
                    {item.paymentRequestId !== null
                      ? item.paymentStatus === 'AwaitingGateway'
                        ? <button className="btn btn-outline-primary btn-sm" type="button" disabled={busy}
                            onClick={() => openCash({ id: item.paymentRequestId!, billingDraftId: item.id,
                              businessId: item.businessId, businessName: item.businessName,
                              amount: item.amount, currencyCode: item.currencyCode, status: item.paymentStatus! })}>
                            Record Cash
                          </button>
                        : <span className="text-secondary small">Already prepared</span>
                      : <button className="btn btn-outline-primary btn-sm" type="button"
                          disabled={busy || !item.periodStartDate || !item.periodEndDate}
                          onClick={() => selectDraft(item.id)}>Prepare Payment</button>}
                  </td>
                </tr>)}</tbody>
              </table>
            </div>
            <div className="d-flex justify-content-between align-items-center mt-3 gap-2">
              <span className="small text-secondary">{records.total} drafts · Page {page}</span>
              {(page > 1 || page * records.pageSize < records.total) && <div className="d-flex gap-2">
                <button className="btn btn-outline-secondary btn-sm" type="button"
                  disabled={page === 1} onClick={() => setPage(p => p - 1)}>Previous</button>
                <button className="btn btn-outline-secondary btn-sm" type="button"
                  disabled={page * records.pageSize >= records.total}
                  onClick={() => setPage(p => p + 1)}>Next</button>
              </div>}
            </div>
          </>}
    </section>}

    {historyTab === 'payments' && <section className="content-section mt-2">
      <div className="d-flex align-items-center justify-content-between gap-2 flex-wrap mb-3">
        <h2 className="mb-0">Payment Requests</h2>
        <button type="button" className="btn btn-outline-secondary btn-sm" disabled={busy}
          onClick={() => setReload(value => value + 1)}>Refresh</button>
      </div>
      {paymentLoadError ? <p role="alert" className="text-danger">{paymentLoadError}</p>
        : !payments ? <p role="status">Loading payment requests…</p>
        : payments.total === 0 ? <p className="text-secondary">No payment requests prepared.</p>
        : payments && <div className="table-responsive">
          <table className="table platform-table align-middle">
            <thead><tr><th>Request ID</th><th>Draft</th><th>Business</th>
              <th>Amount</th><th>Status</th><th>Action</th></tr></thead>
            <tbody>{payments.items.map(item => <tr key={item.id}>
              <td>#{item.id}</td>
              <td>#{item.billingDraftId}</td>
              <td>{item.businessName} (#{item.businessId})</td>
              <td>{money(item.amount, item.currencyCode)}</td>
              <td>{paymentStatusLabel(item.status)}</td>
              <td>{item.status === 'AwaitingGateway' && <button type="button"
                className="btn btn-outline-primary btn-sm" disabled={busy}
                onClick={() => openCash(item)}>Record Cash</button>}</td>
            </tr>)}</tbody>
          </table>
        </div>}
      {payments && (paymentPage > 1 || paymentPage * payments.pageSize < payments.total) && <div className="d-flex justify-content-between align-items-center gap-2 mt-3">
        <span className="small text-secondary">{payments.total} payment requests · Page {paymentPage}</span>
        <div className="d-flex gap-2">
          <button className="btn btn-outline-secondary btn-sm" type="button"
            disabled={busy || paymentPage === 1}
            onClick={() => setPaymentPage(n => n - 1)}>Previous requests</button>
          <button className="btn btn-outline-secondary btn-sm" type="button"
            disabled={busy || paymentPage * payments.pageSize >= payments.total}
            onClick={() => setPaymentPage(n => n + 1)}>Next requests</button>
        </div>
      </div>}
    </section>}
    {historyTab === 'reconciliation' && <section className="content-section mt-2">
      <div className="d-flex justify-content-between align-items-center gap-2 mb-3">
        <h2 className="mb-0">Payment Reconciliation</h2>
        <button className="btn btn-outline-secondary btn-sm" type="button"
          disabled={busy || loading} onClick={() => setReload(value => value + 1)}>Refresh</button>
      </div>
      <p className="small text-secondary">
        Recorded captured payments, processed refunds and remaining amounts. These totals
        are not settlement, revenue, or tax invoice totals.
      </p>
      {reconciliationLoadError ? <p role="alert" className="text-danger">{reconciliationLoadError}</p>
        : !reconciliation ? <p role="status">Loading reconciliation…</p>
        : reconciliation.items.length === 0
        ? <p className="text-secondary">No verified captures recorded.</p>
        : reconciliation && <div className="table-responsive">
            <table className="table platform-table align-middle">
              <thead><tr><th>Payment</th><th>Business</th><th>Captured</th>
                <th>Refunded</th><th>Remaining</th><th>Review</th></tr></thead>
              <tbody>{reconciliation.items.map(item => <tr key={item.id}>
                <td>#{item.id}<small className="d-block text-secondary">{item.paymentMethod === 'Cash'
                  ? `Cash · ${item.cashReceiptReference}` : `Razorpay · ${item.providerPaymentId ?? ''}`}</small></td>
                <td>{item.businessName}<small className="d-block text-secondary">#{item.businessId}</small></td>
                <td>{money(item.amount, item.currencyCode)}</td>
                <td>{money(item.refundedAmount, item.currencyCode)}</td>
                <td>{money(item.netAmount, item.currencyCode)}</td>
                <td>{item.activationStatus}</td>
              </tr>)}</tbody>
            </table>
          </div>}
      {reconciliation && <p className="small text-secondary">
        Showing {reconciliation.items.length} of {reconciliation.total} captured payments · Page {reconciliationPage}.
      </p>}
      {reconciliation && (reconciliationPage > 1 || reconciliationPage * reconciliation.pageSize < reconciliation.total) && <div className="d-flex gap-2 mt-2">
        <button className="btn btn-outline-secondary btn-sm" type="button"
          disabled={busy || reconciliationPage === 1}
          onClick={() => setReconciliationPage(n => n - 1)}>Previous captures</button>
        <button className="btn btn-outline-secondary btn-sm" type="button"
          disabled={busy || reconciliationPage * reconciliation.pageSize >= reconciliation.total}
          onClick={() => setReconciliationPage(n => n + 1)}>Next captures</button>
      </div>}
      <h3 className="h6 mt-4">Orders requiring reconciliation</h3>
      {reconciliation?.unresolvedOrders.length === 0
        ? <p className="small text-secondary">No uncertain gateway orders.</p>
        : reconciliation?.unresolvedOrders.map(item => <div key={item.id}
            className="d-flex justify-content-between align-items-center gap-2 border-bottom py-2">
            <span><strong>Request #{item.id}</strong> · {item.businessName} · {item.status}</span>
            <button type="button" className="btn btn-outline-primary btn-sm" disabled={busy}
              onClick={() => {
                setReconcileRequestId(item.id)
                setReconcileOrderId('')
                setReconcileReason('')
              }}>Verify Order</button>
          </div>)}

    </section>}
    {actionOpen && <dialog ref={actionDialog} className="entry-dialog" aria-labelledby="billing-action-title"
      onCancel={event => { event.preventDefault(); cancelAction() }}
      onKeyDownCapture={event => {
        if (event.key === 'Escape') { event.preventDefault(); event.stopPropagation(); cancelAction() }
      }}>
      {error && <p className="text-danger small" role="alert">{error}</p>}
      {preview && <>
        <h3 id="billing-action-title" className="h5">Subscription Payment — {preview.businessName}</h3>
        <dl className="detail-list">
          <div><dt>Plan</dt><dd>{preview.planCode} · {preview.billingCycle} (v{preview.version})</dd></div>
          <div><dt>Period</dt><dd>{preview.periodStartDate} – {preview.periodEndDate} (end exclusive)</dd></div>
        </dl>
        <div className="mb-3">
          <div className="small text-secondary">Total payable</div>
          <strong className="fs-4">{money(preview.amount, preview.currencyCode)}</strong>
        </div>
        <form onSubmit={event => void createDraft(event)}>
          <label htmlFor="collection-mode" className="form-label">Payment method</label>
          <select id="collection-mode" className="form-select mb-2" disabled={busy || collectionStarted}
            value={collectionMode} onChange={event => setCollectionMode(event.target.value as typeof collectionMode)}>
            <option value="online">Online</option>
            <option value="cash">Cash</option>
            <option value="draft">Draft only</option>
          </select>
          {collectionMode === 'cash' && <>
            <p className="small text-secondary">Confirm only after receiving full cash.</p>
            <label htmlFor="collection-reference" className="form-label">Cash receipt reference</label>
            <input id="collection-reference" className="form-control mb-2" required minLength={3}
              maxLength={80} disabled={busy || collectionStarted} value={cashReference}
              onChange={event => setCashReference(event.target.value)} />
          </>}
          {collectionMode === 'online' && <p className="small text-secondary">Owner pays online. Activation follows verified payment.</p>}
          <label htmlFor="billing-reason" className="form-label">Reason</label>
          <textarea id="billing-reason" className="form-control" rows={2}
            minLength={10} maxLength={200} required disabled={busy || collectionStarted} value={reason}
            onChange={event => setReason(event.target.value)}
            placeholder="Collection or billing details" />
          <div className="form-footer">
            <button className="btn btn-outline-secondary" type="button" disabled={busy}
              onClick={cancelAction}>Cancel</button>
            <button className="btn btn-primary" type="submit"
              disabled={busy || reason.trim().length < 10 ||
                (collectionMode === 'cash' && cashReference.trim().length < 3)}>
              {busy ? 'Saving…' : collectionMode === 'cash' ? 'Confirm Cash Received'
                : collectionMode === 'online' ? 'Prepare Online Payment' : 'Confirm Draft'}
            </button>
          </div>
        </form>
      </>}
      {selectedDraftId !== null && <>
      <h3 id="billing-action-title" className="h5">Prepare Payment Request for Draft #{selectedDraftId}</h3>
      <p className="text-secondary small">
        Internal unpaid request only. No gateway order, tax invoice or activation.
      </p>
      <form onSubmit={event => void preparePayment(event)}>
        <label className="form-label" htmlFor="payment-preparation-reason">Reason</label>
        <textarea id="payment-preparation-reason" className="form-control" rows={2}
          minLength={10} maxLength={200} required disabled={busy} value={paymentReason}
          onChange={event => setPaymentReason(event.target.value)} />
        <div className="form-footer">
          <button type="button" className="btn btn-outline-secondary" disabled={busy}
            onClick={cancelAction}>Cancel</button>
          <button className="btn btn-primary" disabled={busy || paymentReason.trim().length < 10}>
            {busy ? 'Preparing…' : 'Confirm Preparation'}
          </button>
        </div>
      </form>
    </>}
      {cashRequest && <form onSubmit={event => void recordCash(event)}>
        <h3 id="billing-action-title" className="h5">Record Cash — Request #{cashRequest.id}</h3>
        <p>{cashRequest.businessName} · Due {money(cashRequest.amount, cashRequest.currencyCode)}</p>
        <p className="small text-secondary">Confirm physical cash already received in full. This records a receipt and applies the existing subscription-period rules. Do not record cash if online collection is pending.</p>
        <label className="form-label" htmlFor="cash-amount">Cash received ({cashRequest.currencyCode})</label>
        <input id="cash-amount" className="form-control" type="number" step="0.01" min="0"
          required disabled={busy} value={cashAmount} onChange={event => setCashAmount(event.target.value)} />
        <label className="form-label mt-2" htmlFor="cash-reference">Cash receipt reference</label>
        <input id="cash-reference" className="form-control" required maxLength={80} disabled={busy}
          value={cashReference} onChange={event => setCashReference(event.target.value)} />
        <label className="form-label mt-2" htmlFor="cash-reason">Reason / collection details</label>
        <textarea id="cash-reason" className="form-control" required minLength={10} maxLength={200}
          rows={2} disabled={busy} value={cashReason} onChange={event => setCashReason(event.target.value)} />
        <div className="form-footer">
          <button type="button" className="btn btn-outline-secondary" disabled={busy} onClick={cancelAction}>Cancel</button>
          <button type="submit" className="btn btn-primary" disabled={busy || Number(cashAmount) !== cashRequest.amount ||
            cashReference.trim().length < 3 || cashReason.trim().length < 10}>Confirm Cash Received</button>
        </div>
      </form>}
      {reconcileRequestId !== null && <form
        onSubmit={event => void reconcileOrder(event)}>
        <h3 id="billing-action-title" className="h5">Verify existing order for request #{reconcileRequestId}</h3>
        <p className="small text-secondary">
          Find the existing order in Razorpay by receipt bs_{reconcileRequestId}.
          This checks the provider; it never creates another order or captures money.
        </p>
        <label htmlFor="reconcile-order-id" className="form-label">Razorpay Order ID</label>
        <input id="reconcile-order-id" className="form-control" required disabled={busy}
          placeholder="order_..." value={reconcileOrderId}
          onChange={event => setReconcileOrderId(event.target.value)} />
        <label htmlFor="reconcile-reason" className="form-label mt-2">Reason</label>
        <textarea id="reconcile-reason" className="form-control" required disabled={busy}
          minLength={10} maxLength={200} rows={2} value={reconcileReason}
          onChange={event => setReconcileReason(event.target.value)} />
        <div className="form-footer">
          <button type="button" className="btn btn-outline-secondary" disabled={busy}
            onClick={cancelAction}>Cancel</button>
          <button type="submit" className="btn btn-primary"
            disabled={busy || reconcileReason.trim().length < 10}>Verify with Razorpay</button>
        </div>
      </form>}
    </dialog>}
    <p className="small text-secondary mt-3">
      Tax invoices and refund issuance are not enabled.
    </p>
  </>
}
