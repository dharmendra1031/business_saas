import { useCallback, useEffect, useRef, useState } from 'react'
import { api, ApiResponseError, operationKey, post } from './api'
import { baseQuantity } from './stockQuantity'
import { moneyCents } from './posMoney'
import LookupDialog from './LookupDialog'
import CashRegisterOpening from './CashRegisterOpening'
import { useLocalization } from './Localization'

type InventoryMode = 'StockManaged' | 'Untracked'

export interface Receipt {
  id: number
  businessId?: number
  locationId?: number
  total: number
  subtotal?: number
  discountAmount?: number
  tendered: number
  currencyCode: string
  postedAtUtc: string
  printAvailable?: boolean
  unifiedRefundAvailable?: boolean
  paymentMethod?: 'Cash' | 'Credit' | 'UPI' | 'Mixed'
  initialCashAmount?: number | null
  initialUpiAmount?: number | null
  creditDueDate?: string | null
  outstanding?: number
  paymentStatus?: 'Paid' | 'Partial' | 'Unpaid'
  netInvoiceAmount?: number
  netSettledAmount?: number
  exchange?: { originalSaleId: number; returnId: number; returnTotal: number; difference: number;
    netCashSettlement?: number | null; netUpiSettlement?: number | null;
    exchangeAppliedAmount?: number | null; creditAdjustmentAmount?: number | null } | null
  requestKey?: string
  businessName?: string | null
  locationName?: string | null
  customerId?: number | null
  customerName?: string | null
  timeZoneId?: string | null
  lines: { id: number; productName: string; unitPrice: number; quantity: number;
    productSku?: string | null; unitCode?: string | null; lineTotal?: number | null;
    conversionFactor?: number | null; baseUnitCode?: string | null; inventoryMode?: InventoryMode;
    returnedQuantity?: number | null; remainingQuantity?: number | null;
    returnedAmount?: number | null; remainingAmount?: number | null }[]
}

export interface ReturnOptions {
  path: string; productSearchPath: string; locationId: number; userId: number; canOperate: boolean
  businessId: number; registerRequired?: boolean; creditAdjustment?: boolean
  onRecorded: (id: number, total: number) => void
  onExchangeRecorded: (id: number, replacementId: number) => void
}
interface ReturnRequest {
  locationId: number; requestKey: string; reason: string; expectedRefund: number;
  cashRefundConfirmed: boolean; creditAdjustmentConfirmed?: boolean; upiRefundConfirmed?: boolean;
  cashRefundAmount?: number; upiRefundAmount?: number; creditAdjustmentAmount?: number;
  lines: { lineId: number; quantity: number; restock: boolean }[]
}
interface PostedReturn {
  id: number; saleId: number; requestKey: string; total: number; reason: string; postedAtUtc: string;
  replacementSaleId?: number | null; netCashSettlement?: number | null;
  cashRefundAmount?: number | null; upiRefundAmount?: number | null; creditAdjustmentAmount?: number | null;
  lines: { saleLineId: number; quantity: number; amount: number; restock: boolean }[]
}
interface ReturnPage { items: PostedReturn[]; hasMore: boolean }
interface RefundAllocation { returnAmount: number; creditAdjustment: number; refundAmount: number;
  cashCapacity: number; upiCapacity: number; minimumCashRefund: number; maximumCashRefund: number; canAllocate: boolean }
interface Estimate { total: number; currencyCode: string; canPost: boolean; paymentAllocation?: RefundAllocation;
  lines: { lineId: number; amount: number; canRestock?: boolean }[] }

function hasAllocation(request: ReturnRequest) {
  return request.cashRefundAmount !== undefined || request.upiRefundAmount !== undefined ||
    request.creditAdjustmentAmount !== undefined || request.upiRefundConfirmed !== undefined
}
function validReturnConfirmation(request: ReturnRequest, credit: boolean) {
  if (!hasAllocation(request)) return request.cashRefundConfirmed === !credit && !!request.creditAdjustmentConfirmed === credit
  const cash = moneyCents(request.cashRefundAmount ?? NaN)
  const upi = moneyCents(request.upiRefundAmount ?? NaN)
  const adjustment = moneyCents(request.creditAdjustmentAmount ?? NaN)
  return [cash, upi, adjustment, cash + upi + adjustment].every(Number.isSafeInteger) &&
    cash + upi + adjustment === moneyCents(request.expectedRefund) &&
    request.cashRefundConfirmed === (cash > 0) && !!request.upiRefundConfirmed === (upi > 0) &&
    !!request.creditAdjustmentConfirmed === (adjustment > 0) && (credit || adjustment === 0)
}

function returnStorageKey(options: ReturnOptions) {
  return `cash-return:${options.userId}:${options.locationId}:${options.path}`
}

function readPending(options: ReturnOptions): { request: ReturnRequest | null; error: string } {
  try {
    const raw = sessionStorage.getItem(returnStorageKey(options))
    if (!raw) return { request: null, error: '' }
    const request = JSON.parse(raw) as ReturnRequest
    if (request.locationId !== options.locationId ||
      typeof request.requestKey !== 'string' || !/^[0-9a-f]{32}$/.test(request.requestKey) ||
      typeof request.reason !== 'string' || request.reason.length < 5 || request.reason.length > 200 ||
      !Array.isArray(request.lines) || !request.lines.length || request.lines.length > 100 ||
      request.lines.some(line => !Number.isSafeInteger(line.lineId) || line.lineId <= 0 ||
        !Number.isFinite(line.quantity) || line.quantity < 0.001 || line.quantity > 1000000 ||
        Math.abs(Math.round(line.quantity * 1000) - line.quantity * 1000) > 0.000001 ||
        typeof line.restock !== 'boolean') ||
      new Set(request.lines.map(line => line.lineId)).size !== request.lines.length ||
      !validReturnConfirmation(request, !!options.creditAdjustment) ||
      !Number.isFinite(request.expectedRefund) || request.expectedRefund < 0)
      throw new Error('Invalid pending return')
    return { request, error: '' }
  } catch {
    return { request: null, error: 'Pending return storage is unavailable. Check return history before recording another refund.' }
  }
}

function ReturnHistory({ receipt, options, timeZone }: {
  receipt: Receipt; options: ReturnOptions; timeZone: string
}) {
  const [page, setPage] = useState(1)
  const [result, setResult] = useState<ReturnPage | null>(null)
  const [error, setError] = useState('')
  const [reload, setReload] = useState(0)
  const [expanded, setExpanded] = useState<number | null>(null)
  useEffect(() => {
    let active = true
    setResult(null); setError(''); setExpanded(null)
    api<ReturnPage>(options.path + '/returns?' + new URLSearchParams({
      locationId: String(options.locationId), page: String(page)
    })).then(value => { if (active) setResult(value) })
      .catch(() => { if (active) setError('Unable to load return history.') })
    return () => { active = false }
  }, [options.path, options.locationId, page, reload])
  const money = (value: number) => receipt.currencyCode + ' ' + value.toFixed(2)
  return <section className="mt-3" aria-label="Return history">
    <h3 className="h6">Return history</h3>
    {error ? <p role="alert">{error} <button className="btn btn-sm btn-outline-secondary" type="button"
      onClick={() => setReload(value => value + 1)}>Retry</button></p> :
      !result ? <p role="status">Loading returns…</p> :
      !result.items.length ? <p className="small">No posted returns.</p> : <>
        <div className="table-responsive"><table className="table table-sm align-middle">
          <thead><tr><th scope="col">Return</th><th scope="col">Posted</th><th scope="col">Reason</th><th scope="col" className="text-end">Return value</th></tr></thead>
          <tbody>{result.items.map(item => <tr key={item.id}>
            <td><button type="button" className="btn btn-link p-0" aria-expanded={expanded === item.id}
              onClick={() => setExpanded(expanded === item.id ? null : item.id)}>Return #{item.id}</button>
              {expanded === item.id && <div className="small mt-1">{item.lines.map(line => <div key={line.saleLineId}>
                {receipt.lines.find(x => x.id === line.saleLineId)?.productName ?? 'Line #' + line.saleLineId}: {line.quantity} {receipt.lines.find(x => x.id === line.saleLineId)?.unitCode ?? ''} · {money(line.amount)} · {line.restock ? 'Restocked' : 'Not restocked'}
              </div>)}</div>}</td>
            <td>{new Date(item.postedAtUtc).toLocaleString(undefined, { timeZone })}</td>
            <td>{item.reason}{item.cashRefundAmount != null && <small className="d-block">
              Cash: {money(item.cashRefundAmount)} · UPI: {money(item.upiRefundAmount ?? 0)} · Credit adjustment: {money(item.creditAdjustmentAmount ?? 0)}
              </small>}{item.replacementSaleId != null && <small className="d-block">
              Exchange · Invoice #{item.replacementSaleId} · {
                item.netCashSettlement == null ? 'Settlement requires reconciliation' :
                item.netCashSettlement > 0 ? 'Cash collected: ' + money(item.netCashSettlement) :
                item.netCashSettlement < 0 ? 'Cash refunded: ' + money(-item.netCashSettlement) : 'No cash settlement'
              }</small>}</td><td className="text-end">{money(item.total)}</td>
          </tr>)}</tbody>
        </table></div>
        {(page > 1 || result.hasMore) && <div className="d-flex gap-2 align-items-center">
          <button type="button" className="btn btn-outline-secondary btn-sm" disabled={page === 1} onClick={() => setPage(value => value - 1)}>Previous</button>
          <span>Page {page}</span><button type="button" className="btn btn-outline-secondary btn-sm" disabled={!result.hasMore} onClick={() => setPage(value => value + 1)}>Next</button>
        </div>}
      </>}
  </section>
}

export function ReturnEstimate({ receipt, options, pos = false, onBlocked }: {
  receipt: Receipt; options: ReturnOptions; pos?: boolean; onBlocked?: (blocked: boolean) => void
}) {
  const { t } = useLocalization()
  const key = returnStorageKey(options)
  const [restored] = useState(() => readPending(options))
  const [pending, setPending] = useState(restored.request)
  const [quantities, setQuantities] = useState<Record<number, string>>({})
  const [dispositions, setDispositions] = useState<Record<number, string>>({})
  const [estimate, setEstimate] = useState<Estimate | null>(null)
  const [reason, setReason] = useState('')
  const [confirmed, setConfirmed] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [registerReady, setRegisterReady] = useState(false)
  const [registerRejected, setRegisterRejected] = useState(false)
  const [registerRefresh, setRegisterRefresh] = useState(0)
  const settlementDialog = useRef<HTMLDialogElement>(null)
  const credit = options.creditAdjustment === true
  const unified = receipt.unifiedRefundAvailable === true || receipt.paymentMethod === 'Mixed' || receipt.paymentMethod === 'UPI'
  const allocation = estimate?.paymentAllocation
  const [cashRefund, setCashRefund] = useState('0')
  const cashCents = moneyCents(cashRefund)
  const refundCents = moneyCents(allocation?.refundAmount ?? 0)
  const upiCents = refundCents - cashCents
  const allocationValid = !!allocation && allocation.canAllocate &&
    [cashCents, refundCents, upiCents, moneyCents(allocation.creditAdjustment)].every(Number.isSafeInteger) &&
    cashCents >= moneyCents(allocation.minimumCashRefund) && cashCents <= moneyCents(allocation.maximumCashRefund) &&
    upiCents >= 0 && upiCents <= moneyCents(allocation.upiCapacity) &&
    refundCents + moneyCents(allocation.creditAdjustment) === moneyCents(estimate?.total ?? NaN)
  const needsCash = pending ? hasAllocation(pending) ? (pending.cashRefundAmount ?? 0) > 0 : !credit :
    unified ? cashCents > 0 : !credit
  const registerRequired = needsCash && (options.registerRequired === true || registerRejected)
  useEffect(() => { if (registerRequired && !registerReady) setConfirmed(false) }, [registerRequired, registerReady])
  const registerPanel = registerRequired && <CashRegisterOpening key={registerRefresh}
    userId={options.userId} businessId={options.businessId} locationId={options.locationId}
    currencyCode={receipt.currencyCode} canOperate={options.canOperate} disabled={busy} required onReady={setRegisterReady} />
  const lock = useRef(false)
  const mounted = useRef(true)
  const exchangeRecovery = pos && !credit ? readExchange(options) : null
  const settlementOpen = pos && !!estimate?.canPost && options.canOperate && !pending
  useEffect(() => {
    onBlocked?.(busy || settlementOpen || !!pending || !!restored.error)
  }, [busy, settlementOpen, pending, restored.error, !!exchangeRecovery?.pending, exchangeRecovery?.error, onBlocked])
  useEffect(() => {
    if (!settlementOpen) return
    const dialog = settlementDialog.current
    dialog?.showModal()
    return () => dialog?.close()
  }, [settlementOpen])
  useEffect(() => {
    mounted.current = true
    return () => { mounted.current = false }
  }, [])
  const available = (line: Receipt['lines'][number]) => Math.max(0, line.remainingQuantity ?? 0)
  const selected = receipt.lines.filter(line => (quantities[line.id] ?? '') !== '' && Number(quantities[line.id]) !== 0)
  const valid = selected.length > 0 && selected.every(line => {
    const value = Number(quantities[line.id])
    return value <= available(line) && baseQuantity(value, line.conversionFactor ?? 1) !== null
  })
  function change(next: Record<number, string>) {
    setQuantities(next); setEstimate(null); setConfirmed(false); setError('')
  }
  function previewCents(line: Receipt['lines'][number]) {
    const quantity = Number(quantities[line.id] ?? 0)
    if (quantity === 0) return 0
    const sold = Math.round(line.quantity * 1000)
    const earlier = Math.round((line.returnedQuantity ?? 0) * 1000)
    const requested = Math.round(quantity * 1000)
    const amount = moneyCents(line.lineTotal ?? NaN)
    const previouslyReturned = moneyCents(line.returnedAmount ?? 0)
    if (![sold, earlier, requested, amount, previouslyReturned].every(Number.isSafeInteger) ||
      sold <= 0 || earlier < 0 || requested <= 0 || requested > sold - earlier ||
      baseQuantity(quantity, line.conversionFactor ?? 1) === null) return NaN
    const numerator = BigInt(amount) * BigInt(earlier + requested)
    const cumulative = Number((numerator * 2n + BigInt(sold)) / (2n * BigInt(sold)))
    return cumulative >= previouslyReturned ? cumulative - previouslyReturned : NaN
  }
  const previewTotal = pos ? receipt.lines.reduce((sum, line) => sum + previewCents(line), 0) : 0
  function finish(record: PostedReturn, request: ReturnRequest) {
    if (!Number.isSafeInteger(record.id) || record.id <= 0 || record.saleId !== receipt.id ||
      record.requestKey !== request.requestKey || record.total !== request.expectedRefund ||
      record.reason !== request.reason ||
      (record.cashRefundAmount ?? null) !== (request.cashRefundAmount ?? null) ||
      (record.upiRefundAmount ?? null) !== (request.upiRefundAmount ?? null) ||
      (record.creditAdjustmentAmount ?? null) !== (request.creditAdjustmentAmount ?? null) ||
      record.lines.length !== request.lines.length ||
      !request.lines.every(line => record.lines.some(saved => saved.saleLineId === line.lineId &&
        saved.quantity === line.quantity && saved.restock === line.restock)))
      throw new Error('Return response could not be verified.')
    sessionStorage.removeItem(key)
    setPending(null)
    if (mounted.current) options.onRecorded(record.id, record.total)
  }
  async function recordReturn(request: ReturnRequest, checkOnly = false) {
    if (lock.current) return
    lock.current = true; onBlocked?.(true); setBusy(true); setError('')
    try {
      if (checkOnly) {
        const result = await api<ReturnPage>(options.path + '/returns?' + new URLSearchParams({
          locationId: String(options.locationId), requestKey: request.requestKey
        }))
        if (!result.items.length) {
          setError('No matching posted return found yet. Do not refund again. Retry recording with the same request.')
          return
        }
        if (result.items.length !== 1) throw new Error('Unexpected return history. Reconcile before retrying.')
        finish(result.items[0], request)
      } else {
        // Persist before sending so a lost response or reload cannot generate a second key.
        sessionStorage.setItem(key, JSON.stringify(request))
        setPending(request)
        finish(await post<PostedReturn>(options.path + '/returns', request), request)
      }
    } catch (cause) {
      if (cause instanceof ApiResponseError && cause.code === 'REGISTER_REQUIRED') {
        setRegisterRejected(true); setRegisterReady(false); setRegisterRefresh(x => x + 1)
        setError('Open your cash register and retry the same recording. Do not refund cash again.')
      } else if (!hasAllocation(request) && cause instanceof ApiResponseError && cause.code === 'RETURN_REJECTED') {
        try { sessionStorage.removeItem(key); setPending(null); setEstimate(null); setConfirmed(false) } catch { /* Keep recovery available. */ }
        setError(cause.message + (credit ? ' Recalculate the credit adjustment before retrying.' : ' Reconcile cash already refunded before making any new return.'))
      } else {
        setError((cause instanceof Error ? cause.message : 'Unable to verify return.') +
          ' Check return history or retry the same recording. Do not refund again.')
      }
    } finally { lock.current = false; setBusy(false) }
  }
  if (!pending && (exchangeRecovery?.pending || exchangeRecovery?.error)) return <p role="alert" className="p-2">An exchange request is unresolved. Recover it from the existing invoice receipt before recording a return.</p>
  if (pending) return <section className="border rounded p-2 mb-3" aria-label="Return recovery">
    <h3 className="h6">{t('posReturn.verifyPrevious')}</h3>
    <p>{t('posReturn.returnValue')}: <strong>{receipt.currencyCode} {pending.expectedRefund.toFixed(2)}</strong>. {t('posReturn.doNotRefund')}</p>
    {hasAllocation(pending) && <p className="small">Cash: {pending.cashRefundAmount} · UPI: {pending.upiRefundAmount} · Credit adjustment: {pending.creditAdjustmentAmount}</p>}
    {registerPanel}
    {error && <p role="alert" className="text-danger">{error}</p>}
    <div className="d-flex flex-wrap gap-2">
      <button type="button" className="btn btn-outline-secondary" disabled={busy} onClick={() => void recordReturn(pending, true)}>{t('posReturn.checkPosted')}</button>
      <button type="button" className="btn btn-primary" disabled={busy || !options.canOperate} onClick={() => void recordReturn(pending)}>{t('posReturn.retryRecording')}</button>
    </div>
  </section>
  const canRestock = (line: Receipt['lines'][number]) =>
    line.inventoryMode !== 'Untracked' && estimate?.lines.find(item => item.lineId === line.id)?.canRestock !== false
  const canRecord = !!estimate?.canPost && options.canOperate && valid && !busy && !restored.error &&
    reason.trim().length >= 5 && confirmed && (!unified || allocationValid) && (!registerRequired || registerReady) && selected.every(line => !canRestock(line) || !!dispositions[line.id])
  return <section className={pos ? 'pos-return-estimate' : 'border rounded p-2 mb-3'} aria-label="Return estimate">
    {!pos && <h3 className="h6">Return estimate</h3>}
    <p className="small mb-2">{unified ? t('posReturn.helpMixed') : credit ? t('posReturn.helpCredit') : t('posReturn.helpCash')}</p>
    <button type="button" className="btn btn-outline-secondary btn-sm mb-2" disabled={busy || !receipt.lines.some(line => available(line) > 0)}
      onClick={() => change(Object.fromEntries(receipt.lines.map(line => [line.id, String(available(line))])))}>
      {t('posReturn.selectRemaining')}
    </button>
    <form onSubmit={async event => {
      event.preventDefault()
      if (!valid || busy || lock.current) return
      lock.current = true; onBlocked?.(true); setBusy(true); setError(''); setEstimate(null); setConfirmed(false)
      try {
        const quote = await post<Estimate>(options.path + '/return-estimate', { locationId: options.locationId,
          ...(unified ? { previewPaymentAllocation: true } : {}),
          lines: selected.map(line => ({ lineId: line.id, quantity: Number(quantities[line.id]) })) })
        setCashRefund(String(quote.paymentAllocation?.minimumCashRefund ?? 0))
        setEstimate(quote)
      } catch (cause) {
        setError(cause instanceof Error ? cause.message : 'Unable to calculate return estimate.')
      } finally { lock.current = false; setBusy(false) }
    }}>
      <div className="table-responsive"><table className="table table-sm align-middle">
        <thead><tr><th scope="col">{t('pos.item')}</th>{pos && <th scope="col" className="text-end">{t('pricing.sellingPrice')}</th>}<th scope="col">{t('posReturn.quantity')}</th><th scope="col" className="text-end">{t('posReturn.estimatedAmount')}</th></tr></thead>
        <tbody>{receipt.lines.map(line => <tr key={line.id}>
          <td>{line.productName}
            <small className="d-block">{t('posReturn.sold')}: {line.quantity} · {t('posReturn.returned')}: {line.returnedQuantity ?? '—'} · {t('posReturn.remaining')}: {line.remainingQuantity ?? '—'} {line.unitCode}</small></td>
          {pos && <td className="text-end text-nowrap">{receipt.currencyCode} {line.unitPrice.toFixed(2)}</td>}
          <td><div className={pos ? 'pos-quantity-control' : undefined}>
            {pos && <button type="button" aria-label={`Decrease return quantity of ${line.productName}`}
              disabled={busy || !(Number(quantities[line.id] ?? 0) > 0)}
              onClick={() => change({ ...quantities, [line.id]: String(Math.max(0, Number(quantities[line.id] ?? 0) - 1)) })}>−</button>}
            <input type="number" className="form-control form-control-sm" min="0" max={available(line)} step="0.001"
            aria-label={`Return quantity for ${line.productName}`} disabled={busy || available(line) === 0} value={quantities[line.id] ?? (pos ? '0' : '')}
            onFocus={event => event.currentTarget.select()}
            onChange={event => change({ ...quantities, [line.id]: event.target.value })} />
            {pos && <button type="button" aria-label={`Increase return quantity of ${line.productName}`}
              disabled={busy || Number(quantities[line.id] ?? 0) >= available(line)}
              onClick={() => change({ ...quantities, [line.id]: String(Math.min(available(line), Number(quantities[line.id] ?? 0) + 1)) })}>+</button>}
            </div>
            {line.inventoryMode !== 'Untracked' && line.conversionFactor != null && Number(quantities[line.id] ?? '') !== 0 &&
              <small className="d-block mt-1">{baseQuantity(Number(quantities[line.id]), line.conversionFactor) === null
                ? 'Enter a quantity that converts exactly to three stock decimals.'
                : `${baseQuantity(Number(quantities[line.id]), line.conversionFactor)} ${line.baseUnitCode ?? 'base units'} stock equivalent`}
              </small>}</td>
          <td className="text-end">{estimate?.lines.some(item => item.lineId === line.id)
            ? estimate.currencyCode + ' ' + estimate.lines.find(item => item.lineId === line.id)!.amount.toFixed(2)
            : pos && Number.isSafeInteger(previewCents(line)) ? receipt.currencyCode + ' ' + (previewCents(line) / 100).toFixed(2) : '—'}</td>
        </tr>)}</tbody>
      </table></div>
      {(restored.error || error) && <p role="alert" className="text-danger">{restored.error || error}</p>}
      {estimate && <p role="status"><strong>Estimated return amount: {estimate.currencyCode} {estimate.total.toFixed(2)}</strong></p>}
      {pos && <>
        <div className="pos-subtotal-row"><span>{t('posReturn.originalTotal')}</span><strong>{receipt.currencyCode} {receipt.total.toFixed(2)}</strong></div>
        <div className="pos-total-row"><span>{t('posReturn.estimatedValue')}</span><strong>{Number.isSafeInteger(previewTotal)
          ? receipt.currencyCode + ' ' + (previewTotal / 100).toFixed(2) : '—'}</strong></div>
        <p className="small text-body-secondary mb-1">{t('posReturn.serverVerify')}</p>
      </>}
      <button type="submit" className={pos ? 'btn btn-primary pos-record-button w-100' : 'btn btn-outline-primary btn-sm'} disabled={!valid || busy || (pos && (!!restored.error || !options.canOperate))}>
        {busy ? t('posReturn.calculating') : pos ? t('posReturn.action') : 'Calculate estimate'}
      </button>
    </form>
    {estimate && !estimate.canPost && <p className="small mt-2 mb-0">{t('posReturn.previewOnly')}</p>}
    {pos && settlementOpen ? <dialog ref={settlementDialog} className="entry-dialog" aria-label="Refund settlement"
      onCancel={event => { event.preventDefault(); if (!busy && !confirmed) setEstimate(null) }}>
      <div className="d-flex justify-content-between align-items-center mb-2">
        <h3 className="h5 mb-0">{t('posReturn.settlement')}</h3>
        <button type="button" className="btn btn-outline-secondary btn-sm" disabled={busy || confirmed} onClick={() => setEstimate(null)}>{t('posReturn.cancel')}</button>
      </div>
      <div className="pos-total-row"><span>{t('posReturn.returnValue')}</span><strong>{receipt.currencyCode} {estimate?.total.toFixed(2)}</strong></div>
      {settlementFields()}
    </dialog> : !pos || !settlementOpen ? settlementFields() : null}
  </section>

  function settlementFields() {
    return <>
    {allocation && <div className="border rounded p-2 my-2">
      <p className="mb-1">{t('posReturn.creditAdjustment')}: <strong>{receipt.currencyCode} {allocation.creditAdjustment.toFixed(2)}</strong></p>
      <p className="mb-1">{t('posReturn.actualRefund')}: <strong>{receipt.currencyCode} {allocation.refundAmount.toFixed(2)}</strong></p>
      <label className="form-label" htmlFor="return-cash-allocation">{t('posReturn.cashRefund')} ({receipt.currencyCode})</label>
      <input id="return-cash-allocation" className="form-control" type="number" step="0.01"
        min={allocation.minimumCashRefund} max={allocation.maximumCashRefund} value={cashRefund}
        disabled={busy || !estimate?.canPost} onChange={event => { setCashRefund(event.target.value); setConfirmed(false) }} />
      <p className="small mt-1">{t('posReturn.upiRefund')}: {receipt.currencyCode} {Number.isSafeInteger(upiCents) && upiCents >= 0 ? (upiCents / 100).toFixed(2) : '—'}</p>
      {!allocationValid && <p role="status" className="text-danger small mb-0">{t('posReturn.invalidAllocation')}</p>}
    </div>}
    {estimate?.canPost && options.canOperate && <div className="border-top mt-3 pt-2">
      {registerPanel}
      {selected.map(line => !canRestock(line) ? <p key={line.id} className="small mb-2">
        {line.productName} — {t('inventory.refundOnly')}
      </p> : <label key={line.id} className="d-block mb-2">{t('posReturn.stockDisposition')} — {line.productName}{receipt.lines.filter(x => x.productName === line.productName).length > 1 ? ` (${line.unitCode ?? 'unit'})` : ''}
        <select className="form-select form-select-sm" disabled={busy} value={dispositions[line.id] ?? ''}
          onChange={event => { setDispositions({ ...dispositions, [line.id]: event.target.value }); setConfirmed(false) }}>
          <option value="">{t('posReturn.condition')}</option><option value="restock">{t('posReturn.restock')}</option>
          <option value="no-stock">{t('posReturn.damaged')}</option>
        </select></label>)}
      <label className="d-block mb-2">{t('posReturn.reason')}
        <input className="form-control" maxLength={200} disabled={busy} value={reason}
          onChange={event => { setReason(event.target.value); setConfirmed(false) }} />
      </label>
      <label className="form-check mb-2"><input className="form-check-input" type="checkbox" checked={confirmed && (!registerRequired || registerReady)} disabled={busy || registerRequired && !registerReady}
        onChange={event => setConfirmed(event.target.checked)} />
        {unified ? t('posReturn.confirmMixed') : credit ? t('posReturn.confirmCredit') : t('posReturn.confirmCash')}
      </label>
      <button className="btn btn-primary" type="button" disabled={!canRecord}
        onClick={() => {
          if (!canRecord || !estimate) return
          void recordReturn({ locationId: options.locationId, requestKey: operationKey(), reason: reason.trim(),
            expectedRefund: estimate.total, cashRefundConfirmed: unified ? cashCents > 0 : !credit,
            ...(unified && allocation ? { cashRefundAmount: cashCents / 100, upiRefundAmount: upiCents / 100,
              creditAdjustmentAmount: allocation.creditAdjustment, upiRefundConfirmed: upiCents > 0,
              creditAdjustmentConfirmed: allocation.creditAdjustment > 0 } : credit ? { creditAdjustmentConfirmed: true } : {}),
            lines: selected.map(line => ({
              lineId: line.id, quantity: Number(quantities[line.id]), restock: canRestock(line) && dispositions[line.id] === 'restock'
            })) })
        }}>{pos ? t('posReturn.confirm') : credit && !unified ? "Record credit return" : "Record return"}</button>
    </div>}
    </>
  }
}

interface ExchangeProduct {
  id: number; name: string; sku: string; unitCode: string | null; salePrice: number; available: number; inventoryMode?: InventoryMode
  conversions: { unitId: number; unitCode: string; factor: number; salePrice: number }[]
}
interface ExchangeAllocation {
  creditAdjustment: number; appliedToReplacement: number; collectionAmount: number; refundAmount: number
  minimumCashRefund: number; maximumCashRefund: number
  canCollectCash: boolean; canCollectUpi: boolean; canSettle: boolean
}
interface ExchangeQuote {
  currencyCode: string; returnTotal: number; replacementTotal: number; difference: number
  previewOnly?: boolean; grossDifference?: number; paymentAllocation?: ExchangeAllocation
  settlement: 'Collect' | 'Refund' | 'Even'; canPost: boolean
  pricingRevision?: number; discountAmount?: number; maximumDiscount?: number
}
interface ExchangeRequest {
  locationId: number; requestKey: string; reason: string; expectedSettlement: number; settlementConfirmed: true
  pricingRevision?: number; discountAmount?: number
  returns: ReturnRequest['lines']
  replacements: { productId: number; quantity: number; expectedUnitPrice: number;
    expectedBaseUnitCode: string | null; expectedInventoryMode?: InventoryMode; unitId?: number; expectedFactor?: number; editedUnitPrice?: number }[]
}
interface PendingExchange { request: ExchangeRequest; currencyCode: string; returnTotal: number; replacementTotal: number }
interface PostedExchange extends ExchangeQuote {
  returnId: number; originalSaleId: number; replacementSaleId: number; requestKey: string; reason: string
}
function exchangeStorageKey(options: ReturnOptions) {
  return `cash-exchange:${options.userId}:${options.locationId}:${options.path}`
}
function readExchange(options: ReturnOptions): { pending: PendingExchange | null; error: string } {
  try {
    const raw = sessionStorage.getItem(exchangeStorageKey(options))
    if (!raw) return { pending: null, error: '' }
    const saved = JSON.parse(raw) as PendingExchange
    const r = saved.request
    const quantity = (n: number) => Number.isFinite(n) && n >= 0.001 && n <= 1000000 &&
      Math.abs(Math.round(n * 1000) - n * 1000) < 0.000001
    if (!r || r.locationId !== options.locationId || typeof r.requestKey !== 'string' ||
      !/^[0-9a-f]{32}$/.test(r.requestKey) || typeof r.reason !== 'string' || r.reason.length < 5 ||
      r.reason.length > 200 || r.settlementConfirmed !== true ||
      !Number.isFinite(r.expectedSettlement) || !Number.isFinite(saved.returnTotal) ||
      !Number.isFinite(saved.replacementTotal) || saved.returnTotal < 0 || saved.replacementTotal <= 0 ||
      Math.abs(saved.replacementTotal - saved.returnTotal - r.expectedSettlement) > 0.000001 ||
      typeof saved.currencyCode !== 'string' || !Array.isArray(r.returns) || !r.returns.length || r.returns.length > 100 ||
      r.returns.some(x => !Number.isSafeInteger(x.lineId) || x.lineId <= 0 || !quantity(x.quantity) || typeof x.restock !== 'boolean') ||
      new Set(r.returns.map(x => x.lineId)).size !== r.returns.length ||
      !Array.isArray(r.replacements) || !r.replacements.length || r.replacements.length > 100 ||
      r.replacements.some(x => !Number.isSafeInteger(x.productId) || x.productId <= 0 || !quantity(x.quantity) ||
        !Number.isFinite(x.expectedUnitPrice) || x.expectedUnitPrice <= 0 ||
        (x.expectedBaseUnitCode !== null && typeof x.expectedBaseUnitCode !== 'string') ||
        (x.expectedInventoryMode != null && x.expectedInventoryMode !== 'StockManaged' && x.expectedInventoryMode !== 'Untracked') ||
        (x.unitId != null && (!Number.isSafeInteger(x.unitId) || x.unitId <= 0 ||
          !Number.isFinite(x.expectedFactor) || x.expectedFactor! <= 0)) ||
        (x.unitId == null && x.expectedFactor != null)) ||
      new Set(r.replacements.map(x => `${x.productId}:${x.unitId ?? 0}`)).size !== r.replacements.length)
      throw new Error('Invalid pending exchange')
    return { pending: saved, error: '' }
  } catch {
    return { pending: null, error: 'Pending exchange storage is unavailable. Reconcile exchange history before recording another return or exchange.' }
  }
}

function ExchangeEstimate({ receipt, options, pending, onPending, pos = false, onBlocked, previewAllocation = false }: {
  receipt: Receipt; options: ReturnOptions; pending: PendingExchange | null
  onPending: (value: PendingExchange | null) => void
  pos?: boolean; onBlocked?: (blocked: boolean) => void; previewAllocation?: boolean
}) {
  const { t } = useLocalization()
  const [returns, setReturns] = useState<Record<number, { quantity: string; condition: string }>>({})
  const [replacements, setReplacements] = useState<{ product: ExchangeProduct; quantity: string; unitId: number; editedPrice?: string }[]>([])
  const [discount, setDiscount] = useState('')
  const [pricing, setPricing] = useState<{ allowProductPriceEditing: boolean; enableDiscount: boolean } | null>(null)
  const [lookup, setLookup] = useState(false)
  const [search, setSearch] = useState('')
  const [products, setProducts] = useState<ExchangeProduct[]>([])
  const [status, setStatus] = useState('')
  const [quote, setQuote] = useState<ExchangeQuote | null>(null)
  const [reason, setReason] = useState('')
  const [confirmed, setConfirmed] = useState(false)
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  const [registerReady, setRegisterReady] = useState(false)
  const [registerRejected, setRegisterRejected] = useState(false)
  const [registerRefresh, setRegisterRefresh] = useState(0)
  useEffect(() => {
    onBlocked?.(busy || !!pending || lookup || confirmed)
  }, [busy, pending, lookup, confirmed, onBlocked])
  const registerRequired = options.registerRequired === true || registerRejected
  useEffect(() => { if (registerRequired && !registerReady) setConfirmed(false) }, [registerRequired, registerReady])
  const registerPanel = registerRequired && <CashRegisterOpening key={registerRefresh}
    userId={options.userId} businessId={options.businessId} locationId={options.locationId}
    currencyCode={receipt.currencyCode} canOperate={options.canOperate} disabled={busy} required onReady={setRegisterReady} />
  const lock = useRef(false)
  const mounted = useRef(true)
  useEffect(() => {
    mounted.current = true
    return () => { mounted.current = false }
  }, [])
  useEffect(() => {
    const controller = new AbortController()
    api<{ allowProductPriceEditing: boolean; enableDiscount: boolean }>(
      `/businesses/${options.businessId}/cash-sales/pricing?locationId=${options.locationId}`, { signal: controller.signal })
      .then(value => { if (!controller.signal.aborted) setPricing(value) })
      .catch(() => { if (!controller.signal.aborted) setPricing(null) })
    return () => controller.abort()
  }, [options.businessId, options.locationId])
  useEffect(() => {
    if (!lookup) return
    const controller = new AbortController()
    setProducts([]); setStatus('Searching…')
    const timer = setTimeout(() => {
      api<ExchangeProduct[]>(options.productSearchPath + '?' + new URLSearchParams({
        locationId: String(options.locationId), search
      }), { signal: controller.signal }).then(items => {
        if (!controller.signal.aborted) { setProducts(items); setStatus(items.length ? '' : 'No matching products.') }
      }).catch(() => { if (!controller.signal.aborted) setStatus('Unable to search. Edit the search to retry.') })
    }, 200)
    return () => { clearTimeout(timer); controller.abort() }
  }, [lookup, search, options.productSearchPath, options.locationId])
  const selected = receipt.lines.filter(line => Number(returns[line.id]?.quantity ?? '') !== 0)
  const unit = (line: typeof replacements[number]) => line.product.conversions?.find(x => x.unitId === line.unitId)
  const valid = selected.length > 0 && selected.every(line =>
    Number(returns[line.id].quantity) <= (line.remainingQuantity ?? 0) &&
    baseQuantity(Number(returns[line.id].quantity), line.conversionFactor ?? 1) !== null &&
    (line.inventoryMode === 'Untracked' || !!returns[line.id].condition)) && replacements.length > 0 && replacements.every(line =>
    baseQuantity(Number(line.quantity), unit(line)?.factor ?? 1) !== null &&
    Number(line.quantity) <= 1000000)
  const money = (amount: number) => receipt.currencyCode + ' ' + amount.toFixed(2)
  function invalidate() { setQuote(null); setConfirmed(false); setError('') }
  function exchangeItems() {
    return {
      locationId: options.locationId,
      discountAmount: Number(discount || 0),
      returns: selected.map(line => ({ lineId: line.id, quantity: Number(returns[line.id].quantity),
        restock: line.inventoryMode !== 'Untracked' && returns[line.id].condition === 'restock' })),
      replacements: replacements.map(line => {
        const chosen = unit(line)
        return { productId: line.product.id, quantity: Number(line.quantity),
          expectedUnitPrice: chosen?.salePrice ?? line.product.salePrice,
          editedUnitPrice: line.editedPrice ? Number(line.editedPrice) : undefined,
          expectedBaseUnitCode: line.product.unitCode,
          expectedInventoryMode: line.product.inventoryMode ?? 'StockManaged',
          ...(chosen ? { unitId: chosen.unitId, expectedFactor: chosen.factor } : {}) }
      })
    }
  }
  async function record(saved: PendingExchange, checkOnly = false) {
    if (lock.current || previewAllocation) return
    lock.current = true; onBlocked?.(true); setBusy(true); setError('')
    const request = saved.request
    try {
      if (!checkOnly) {
        sessionStorage.setItem(exchangeStorageKey(options), JSON.stringify(saved))
        onPending(saved)
      }
      const result = checkOnly
        ? await api<PostedExchange>(options.path + '/exchanges?' + new URLSearchParams({
          locationId: String(options.locationId), requestKey: request.requestKey
        }))
        : await post<PostedExchange>(options.path + '/exchanges', request)
      if (!Number.isSafeInteger(result.returnId) || result.returnId <= 0 ||
        !Number.isSafeInteger(result.replacementSaleId) || result.replacementSaleId <= 0 ||
        result.replacementSaleId === receipt.id || result.originalSaleId !== receipt.id ||
        result.requestKey !== request.requestKey || result.reason !== request.reason ||
        result.currencyCode !== saved.currencyCode || result.returnTotal !== saved.returnTotal ||
        result.replacementTotal !== saved.replacementTotal || result.difference !== request.expectedSettlement)
        throw new Error('Exchange response could not be verified.')
      sessionStorage.removeItem(exchangeStorageKey(options))
      if (mounted.current) {
        onPending(null)
        options.onExchangeRecorded(result.returnId, result.replacementSaleId)
      }
    } catch (cause) {
      if (mounted.current) {
        if (cause instanceof ApiResponseError && cause.code === 'REGISTER_REQUIRED') {
          setRegisterRejected(true); setRegisterReady(false); setRegisterRefresh(x => x + 1)
        }
        setError((cause instanceof Error ? cause.message : 'Unable to verify exchange.') +
          ' Check the recorded exchange or retry the same request. Do not settle cash again.')
      }
    } finally { lock.current = false; if (mounted.current) setBusy(false) }
  }
  if (pending) return <section className="border rounded p-2 mb-3" aria-label="Exchange recovery">
    <h3 className="h6">Verify previous exchange</h3>
    <p>Confirmed settlement: <strong>{pending.currencyCode} {pending.request.expectedSettlement.toFixed(2)}</strong>. Do not collect or refund cash again.</p>
    {registerPanel}
    {error && <p role="alert" className="text-danger">{error}</p>}
    <div className="d-flex flex-wrap gap-2">
      <button type="button" className="btn btn-outline-secondary" disabled={busy}
        onClick={() => void record(pending, true)}>Check posted exchange</button>
      <button type="button" className="btn btn-primary" disabled={busy || !options.canOperate}
        onClick={() => void record(pending)}>Retry exchange recording</button>
    </div>
  </section>
  const canRecord = !previewAllocation && quote?.canPost === true && options.canOperate && valid && confirmed && (!registerRequired || registerReady) &&
    !busy && reason.trim().length >= 5 && Number.isFinite(quote.difference) &&
    Math.max(Math.abs(quote.difference), quote.returnTotal, quote.replacementTotal) <= Number.MAX_SAFE_INTEGER / 100
  function changeReturn(id: number, field: 'quantity' | 'condition', value: string) {
    setReturns(previous => ({ ...previous, [id]: { ...(previous[id] ?? { quantity: '', condition: '' }), [field]: value } }))
    invalidate()
  }
  return <section className={pos ? 'pos-return-estimate' : 'border rounded p-2 mb-3'} aria-label="Exchange estimate">
    <h3 className="h6">{t('posExchange.title')}</h3>
    <p className="small">Calculation does not post a sale, refund or stock movement. Record only after confirming the actual settlement when posting is available.</p>
    <form onSubmit={async event => {
      event.preventDefault()
      if (!valid || lock.current) return
      lock.current = true; onBlocked?.(true); setBusy(true); invalidate()
      try {
        const result = await post<ExchangeQuote>(options.path + '/exchange-estimate', {
          ...exchangeItems(), ...(previewAllocation ? { previewPaymentAllocation: true } : {})
        })
        if (previewAllocation) {
          const allocation = result.paymentAllocation
          if (!allocation || result.previewOnly !== true || result.canPost !== false ||
            result.currencyCode !== receipt.currencyCode ||
            ![result.returnTotal, result.replacementTotal, allocation.creditAdjustment,
              allocation.appliedToReplacement, allocation.collectionAmount, allocation.refundAmount]
              .every(value => Number.isSafeInteger(moneyCents(value)) && value >= 0) ||
            moneyCents(result.returnTotal) !== moneyCents(allocation.creditAdjustment) +
              moneyCents(allocation.appliedToReplacement) + moneyCents(allocation.refundAmount) ||
            moneyCents(result.replacementTotal) !== moneyCents(allocation.appliedToReplacement) +
              moneyCents(allocation.collectionAmount) ||
            (allocation.collectionAmount > 0 && allocation.refundAmount > 0) ||
            Math.abs(result.difference - (allocation.collectionAmount - allocation.refundAmount)) > 0.000001 ||
            !Number.isFinite(result.difference))
            throw new Error(t('posExchange.invalidQuote'))
        }
        setQuote(result)
      } catch (cause) { setError(cause instanceof Error ? cause.message : 'Unable to calculate exchange.') }
      finally { lock.current = false; setBusy(false) }
    }}>
      <div className="table-responsive"><table className="table table-sm align-middle">
        <thead><tr><th scope="col">{t('posExchange.originalItem')}</th><th scope="col">{t('posExchange.returnQty')}</th><th scope="col">{t('posExchange.condition')}</th></tr></thead>
        <tbody>{receipt.lines.filter(line => (line.remainingQuantity ?? 0) > 0).map(line => <tr key={line.id}>
          <td>{line.productName}<small className="d-block">Remaining: {line.remainingQuantity} {line.unitCode}</small></td>
          <td><input className="form-control form-control-sm" type="number" min="0" max={line.remainingQuantity ?? 0}
            step="0.001" aria-label={'Exchange quantity for ' + line.productName} disabled={busy}
            value={returns[line.id]?.quantity ?? (pos ? '0' : '')} onFocus={event => event.currentTarget.select()} onChange={e => changeReturn(line.id, 'quantity', e.target.value)} /></td>
          <td>{line.inventoryMode === 'Untracked' ? <span className="small">{t('inventory.refundOnly')}</span> :
            <select className="form-select form-select-sm" aria-label={'Exchange condition for ' + line.productName}
            disabled={busy} value={returns[line.id]?.condition ?? ''} onChange={e => changeReturn(line.id, 'condition', e.target.value)}>
            <option value="">Choose condition</option><option value="restock">{t('posExchange.sellable')}</option><option value="no-stock">{t('posExchange.damaged')}</option>
          </select>}</td>
        </tr>)}</tbody>
      </table></div>
      <h4 className="h6">{t('posExchange.replacementItems')}</h4>
      {replacements.length > 0 && <div className="table-responsive"><table className="table table-sm align-middle">
        <thead><tr><th scope="col">Product</th><th scope="col">Unit</th><th scope="col">Qty</th><th scope="col">Rate</th><th scope="col">Action</th></tr></thead>
        <tbody>{replacements.map(line => <tr key={`${line.product.id}:${line.unitId}`}>
          <td>{line.product.name}<small className="d-block">{line.product.sku}</small>
            {line.product.inventoryMode === 'Untracked' && <small className="d-block">{t('inventory.withoutStock')}</small>}</td>
          <td><select className="form-select form-select-sm" aria-label={'Replacement unit for ' + line.product.name} disabled={busy}
            value={line.unitId} onChange={e => {
              const id = Number(e.target.value)
              if (id === line.unitId) return
              if (replacements.some(x => x.product.id === line.product.id && x.unitId === id)) {
                setError('This unit is already selected. Adjust that line instead.')
                return
              }
              setReplacements(items => items.map(x => x.product.id === line.product.id && x.unitId === line.unitId
                ? { ...x, unitId: id, quantity: '1', editedPrice: undefined } : x))
              invalidate()
            }}>
            <option value={0}>{line.product.unitCode ?? 'Base unit'}</option>
            {line.product.conversions?.map(x => <option key={x.unitId} value={x.unitId}>{x.unitCode}</option>)}
          </select></td>
          <td><input className="form-control form-control-sm" type="number" min="0.001" max="1000000" step="0.001"
            aria-label={'Replacement quantity for ' + line.product.name} disabled={busy} value={line.quantity}
            onChange={e => { const quantity = e.target.value; setReplacements(items => items.map(x => x.product.id === line.product.id && x.unitId === line.unitId ? { ...x, quantity } : x)); invalidate() }} /></td>
          <td className="text-nowrap">{money(unit(line)?.salePrice ?? line.product.salePrice)}
            {pricing?.allowProductPriceEditing && <input className="form-control form-control-sm" type="number"
              min="0" step="0.01" aria-label={`${t('pricing.sellingPrice')} · ${line.product.name}`} disabled={busy}
              value={line.editedPrice ?? ''} placeholder={String(unit(line)?.salePrice ?? line.product.salePrice)}
              onChange={event => {
                const editedPrice = event.target.value
                setReplacements(items => items.map(item => item.product.id === line.product.id && item.unitId === line.unitId ? { ...item, editedPrice } : item))
                invalidate()
              }} />}
          </td>
          <td><button type="button" className="btn btn-outline-secondary btn-sm" disabled={busy}
            onClick={() => { setReplacements(items => items.filter(x => x.product.id !== line.product.id || x.unitId !== line.unitId)); invalidate() }}>Remove</button></td>
        </tr>)}</tbody></table></div>}
      {pricing?.enableDiscount && <label className="form-label">
        {t('pricing.discount')}
        <input className="form-control form-control-sm" type="number" min="0" step="0.01" disabled={busy}
          value={discount} onChange={event => { setDiscount(event.target.value); invalidate() }} />
        {quote?.maximumDiscount != null && <small>{t('pricing.availableDiscount')} {money(quote.maximumDiscount)}</small>}
      </label>}
      <div className="d-flex gap-2 flex-wrap">
        <button type="button" className="btn btn-outline-secondary btn-sm" disabled={busy || replacements.length >= 100}
          onClick={() => { setSearch(''); setLookup(true) }}>{pos ? t('posExchange.add') : 'Add replacement'}</button>
        <button type="submit" className="btn btn-outline-primary btn-sm" disabled={!valid || busy}>{busy ? t('posReturn.calculating') : pos ? t('posExchange.calculate') : 'Calculate exchange'}</button>
      </div>
      {error && <p role="alert" className="text-danger mt-2">{error}</p>}
      {quote && <div role="status" className="mt-3">
        <p className="mb-1">{t('posReturn.returnValue')}: {money(quote.returnTotal)}</p>
        <p className="mb-1">{t('posExchange.replacementValue')}: {money(quote.replacementTotal)}</p>
        {previewAllocation && quote.paymentAllocation ? <>
          <div className="pos-subtotal-row"><span>{t('posReturn.creditAdjustment')}</span><strong>{money(quote.paymentAllocation.creditAdjustment)}</strong></div>
          <div className="pos-subtotal-row"><span>{t('posExchange.appliedValue')}</span><strong>{money(quote.paymentAllocation.appliedToReplacement)}</strong></div>
          <div className="pos-total-row"><span>{quote.paymentAllocation.collectionAmount > 0
            ? t('posExchange.collect') : quote.paymentAllocation.refundAmount > 0 ? t('posExchange.refund') : t('posExchange.even')}</span>
            <strong>{money(Math.max(quote.paymentAllocation.collectionAmount, quote.paymentAllocation.refundAmount))}</strong></div>
          {!quote.paymentAllocation.canSettle && <p className="text-danger mb-1">{t('posExchange.methodBlocked')}</p>}
          {quote.paymentAllocation.collectionAmount > 0 && <p className="small mb-1">{t('posExchange.availableMethods')}: {
            [quote.paymentAllocation.canCollectCash ? t('posExchange.cash') : '', quote.paymentAllocation.canCollectUpi ? 'UPI' : ''].filter(Boolean).join(' / ') || '—'}</p>}
          {quote.paymentAllocation.refundAmount > 0 && quote.paymentAllocation.canSettle && <p className="small mb-1">
            {t('posExchange.cashRange')}: {money(quote.paymentAllocation.minimumCashRefund)} – {money(quote.paymentAllocation.maximumCashRefund)}</p>}
        </> : <strong>{quote.settlement === 'Even' ? t('posExchange.even') : (quote.settlement === 'Collect' ? t('posExchange.collect') : t('posExchange.refund')) + ': ' + money(Math.abs(quote.difference))}</strong>}
      </div>}
    </form>
    {previewAllocation && <p className="small mt-2" role="note">{t('posExchange.previewOnly')}</p>}
    {!previewAllocation && quote && !quote.canPost && <p className="small mt-2">{t('posExchange.disabled')}</p>}
    {!previewAllocation && quote?.canPost && options.canOperate && <div className="border-top mt-3 pt-2">
      {registerPanel}
      <label className="d-block mb-2">{t('posExchange.reason')}
        <input className="form-control" maxLength={200} disabled={busy} value={reason}
          onChange={event => { setReason(event.target.value); setConfirmed(false) }} />
      </label>
      <label className="form-check mb-2"><input className="form-check-input" type="checkbox" checked={confirmed && (!registerRequired || registerReady)}
        disabled={busy || registerRequired && !registerReady} onChange={event => setConfirmed(event.target.checked)} />
        {quote.difference > 0 ? t('posExchange.confirmCollect') :
          quote.difference < 0 ? t('posExchange.confirmRefund') : t('posExchange.confirmEven')}
      </label>
      <button type="button" className="btn btn-primary" disabled={!canRecord} onClick={() => {
        if (!canRecord || !quote) return
        void record({ currencyCode: quote.currencyCode, returnTotal: quote.returnTotal, replacementTotal: quote.replacementTotal,
          request: { ...exchangeItems(), requestKey: operationKey(), reason: reason.trim(),
            pricingRevision: quote.pricingRevision, expectedSettlement: quote.difference, settlementConfirmed: true } })
      }}>{pos ? t('posExchange.record') : 'Record exchange'}</button>
    </div>}
    {lookup && <LookupDialog title={t('posExchange.productLookup')} searchId="exchange-product-search" search={search}
      placeholder="Search product, SKU or barcode" columns={['SKU', 'Product', 'Available stock', 'Rate']}
      rows={products.map(product => ({ id: product.id, cells: [product.sku, product.name, product.inventoryMode === 'Untracked' ? t('inventory.withoutStock') : String(product.available), money(product.salePrice)],
        disabled: replacements.some(line => line.product.id === product.id && line.unitId === 0) }))}
      status={status} context={receipt.locationName ?? undefined} onSearch={value => { setProducts([]); setSearch(value) }}
      onSelect={id => { const product = products.find(x => x.id === id); if (product) { setReplacements(items => [...items, { product, quantity: '1', unitId: 0 }]); invalidate() } setLookup(false) }}
      onClose={() => setLookup(false)} />}
  </section>
}

/** Same owner-only receipt workflows, mounted inside the POS cart.
 * A persisted transaction always takes precedence over starting a new operation.
 */
export function PosInvoiceActions({ receipt, options, onBlocked }: {
  receipt: Receipt; options: ReturnOptions; onBlocked: (blocked: boolean) => void
}) {
  const { t } = useLocalization()
  const [returnRecovery] = useState(() => readPending(options))
  const [exchangeRecovery] = useState(() => options.creditAdjustment ? { pending: null, error: '' } : readExchange(options))
  const [pendingExchange, setPendingExchange] = useState(exchangeRecovery.pending)
  const [mode, setMode] = useState<'return' | 'exchange'>(() =>
    exchangeRecovery.pending && !returnRecovery.request ? 'exchange' : 'return')
  const [locked, setLocked] = useState(!!returnRecovery.request || !!exchangeRecovery.pending)
  const invalidRecovery = !!returnRecovery.error || !!exchangeRecovery.error ||
    (!!returnRecovery.request && !!exchangeRecovery.pending)
  const previewAllocation = !!receipt.unifiedRefundAvailable
  const canExchange = options.canOperate && (previewAllocation || (!options.creditAdjustment &&
    receipt.paymentMethod !== 'UPI' && receipt.paymentMethod !== 'Mixed')) &&
    !receipt.exchange && receipt.lines.some(line => (line.remainingQuantity ?? 0) > 0)
  const updateBlocked = useCallback((value: boolean) => {
    setLocked(value)
    onBlocked(value || invalidRecovery)
  }, [onBlocked, invalidRecovery])
  useEffect(() => {
    if (invalidRecovery) onBlocked(true)
  }, [invalidRecovery, onBlocked])
  if (invalidRecovery) return <p className="p-2 text-danger" role="alert">{t('posExchange.recoveryBlocked')}</p>
  return <>
    {(canExchange || pendingExchange || mode === 'exchange') && <div className="pos-basket-toolbar" role="group" aria-label={t('posExchange.mode')}>
      <button type="button" className={mode === 'return' ? 'btn btn-primary btn-sm' : 'btn btn-outline-secondary btn-sm'}
        aria-pressed={mode === 'return'} disabled={locked || !!pendingExchange}
        onClick={() => setMode('return')}>{t('posExchange.return')}</button>
      <button type="button" className={mode === 'exchange' ? 'btn btn-primary btn-sm' : 'btn btn-outline-secondary btn-sm'}
        aria-pressed={mode === 'exchange'} disabled={locked || !canExchange}
        onClick={() => setMode('exchange')}>{t('posExchange.mode')}</button>
    </div>}
    {mode === 'exchange' && (canExchange || pendingExchange)
      ? <ExchangeEstimate receipt={receipt} options={options} pending={pendingExchange}
          onPending={setPendingExchange} pos onBlocked={updateBlocked}
          previewAllocation={previewAllocation && !pendingExchange} />
      : <ReturnEstimate receipt={receipt} options={options} pos onBlocked={updateBlocked} />}
  </>
}

export default function CashReceipt({ receipt, businessName, timeZone, pdfPath, printNotice, backLabel, onBack, returnEstimate, returnNotice }: {
  receipt: Receipt
  businessName: string
  timeZone: string
  pdfPath: string
  printNotice?: string
  backLabel: string
  onBack: () => void
  returnEstimate?: ReturnOptions
  returnNotice?: string
}) {
  const { t } = useLocalization()
  const [showEstimate, setShowEstimate] = useState(() => !!returnEstimate && !!readPending(returnEstimate).request)
  const [restoredExchange] = useState(() => returnEstimate && !returnEstimate.creditAdjustment ? readExchange(returnEstimate) : { pending: null, error: '' })
  const [pendingExchange, setPendingExchange] = useState(restoredExchange.pending)
  const [showExchange, setShowExchange] = useState(!!restoredExchange.pending)
  const returnRecovery = returnEstimate ? readPending(returnEstimate) : null
  const money = (amount: number) => receipt.currencyCode + ' ' + amount.toFixed(2)
  const credit = receipt.paymentMethod === 'Credit' || !!receipt.creditDueDate
  const mixed = receipt.paymentMethod === 'Mixed' || receipt.paymentMethod === 'UPI'
  return <section className="content-section" aria-label={credit ? 'Credit invoice' : 'Cash receipt'}>
    <h2>{credit ? 'Credit invoice' : 'Cash receipt'} #{receipt.id}</h2>
    <p>{receipt.businessName ?? businessName} · {new Date(receipt.postedAtUtc).toLocaleString(undefined, { timeZone: receipt.timeZoneId ?? timeZone })}</p>
    <p className="small mb-2">
      {receipt.locationName && <>Location: <strong>{receipt.locationName}</strong> · </>}
      Customer: <strong>{receipt.customerName || (receipt.customerId ? `Customer #${receipt.customerId}` : 'Walk-in')}</strong>
    </p>
    <div className="table-responsive">
      <table className="table table-sm align-middle" aria-label="Original posted sale lines">
        <thead><tr>
          <th scope="col">Product / SKU</th>
          <th scope="col" className="text-end">Sold quantity</th>
          <th scope="col" className="text-end">Rate</th>
          <th scope="col" className="text-end">Posted amount</th>
        </tr></thead>
        <tbody>{receipt.lines.map(line => <tr key={line.id}>
          <td><strong>{line.productName}</strong>
            {line.productSku && <small className="d-block">{line.productSku}</small>}</td>
          <td className="text-end">{line.quantity}{line.unitCode ? ' ' + line.unitCode : ''}</td>
          <td className="text-end">{money(line.unitPrice)}</td>
          <td className="text-end">{line.lineTotal == null ? '—' : money(line.lineTotal)}</td>
        </tr>)}</tbody>
      </table>
    </div>
    {(receipt.discountAmount ?? 0) > 0 && <p className="mb-1">
      {t('pricing.subtotal')} {money(receipt.subtotal ?? receipt.total + receipt.discountAmount!)}<br />
      {t('pricing.discount')} {money(receipt.discountAmount!)}
    </p>}
    {receipt.exchange ? <p><strong>Replacement invoice total {money(receipt.total)}</strong><br />
      Original invoice #{receipt.exchange.originalSaleId} · Return #{receipt.exchange.returnId}<br />
      Return value {money(receipt.exchange.returnTotal)}<br />
      {receipt.exchange.exchangeAppliedAmount != null ? <>
        {t('posReturn.creditAdjustment')}: {money(receipt.exchange.creditAdjustmentAmount ?? 0)}<br />
        {t('posExchange.appliedValue')}: {money(receipt.exchange.exchangeAppliedAmount)}<br />
        Cash settlement: {money(receipt.exchange.netCashSettlement ?? 0)} · UPI settlement: {money(receipt.exchange.netUpiSettlement ?? 0)}
      </> : receipt.exchange.difference > 0 ? 'Cash collected ' + money(receipt.exchange.difference) :
        receipt.exchange.difference < 0 ? 'Cash refunded ' + money(-receipt.exchange.difference) : 'No cash settlement'}</p> :
      mixed ? <p><strong>Total {money(receipt.total)}</strong><br />
      Cash payment {money(receipt.initialCashAmount ?? 0)} · UPI payment {money(receipt.initialUpiAmount ?? 0)}<br />
      Cash received {money(receipt.tendered)} · Change {money(receipt.tendered - (receipt.initialCashAmount ?? 0))}<br />
      Outstanding {money(receipt.outstanding ?? 0)}{credit && <> · Due date: {receipt.creditDueDate}</>}</p> :
      credit ? <p><strong>Total {money(receipt.total)}</strong><br />
      Outstanding {money(receipt.outstanding ?? receipt.total)}<br />Due date: {receipt.creditDueDate}</p> :
      <p><strong>Total {money(receipt.total)}</strong><br />Cash received {money(receipt.tendered)}<br />
      Change {money(receipt.tendered - receipt.total)}</p>}
    {receipt.paymentStatus && <p className="small mb-2">
      Payment status: <strong>{receipt.paymentStatus}</strong>
      {receipt.netInvoiceAmount != null && <> · Net invoice: {money(receipt.netInvoiceAmount)}</>}
      {receipt.netSettledAmount != null && <> · Net settled: {money(receipt.netSettledAmount)}</>}
    </p>}
    {printNotice && <p role="status" className="small text-body-secondary">{printNotice}</p>}
    {receipt.printAvailable
      ? <a className="btn btn-outline-secondary me-2" href={pdfPath} target="_blank" rel="noopener noreferrer">{receipt.exchange ? 'Print exchange invoice' : credit ? 'Print credit invoice' : 'Print receipt'}</a>
      : <p className="small text-body-secondary" role="status">RDLC printing requires a Windows report host.</p>}
    {restoredExchange.error && <p role="alert" className="text-danger">{restoredExchange.error}</p>}
    {returnEstimate && !receipt.exchange && !pendingExchange && !restoredExchange.error && returnEstimate.canOperate && <button type="button" className="btn btn-outline-secondary me-2" aria-expanded={showEstimate}
      onClick={() => { setShowExchange(false); setShowEstimate(value => !value) }}>{showEstimate ? 'Close estimate' : 'Estimate return'}</button>}
    {!mixed && !receipt.unifiedRefundAvailable && returnEstimate && !receipt.exchange && !pendingExchange && !restoredExchange.error && !returnRecovery?.request &&
      !returnRecovery?.error && returnEstimate.canOperate && !credit && receipt.lines.some(line => (line.remainingQuantity ?? 0) > 0) && !showEstimate &&
      <button type="button" className="btn btn-outline-secondary me-2" aria-expanded={showExchange}
        onClick={() => setShowExchange(value => !value)}>{showExchange ? 'Close exchange' : 'Estimate exchange'}</button>}
    <button type="button" className="btn btn-primary" onClick={onBack}>{backLabel}</button>
    {returnNotice && <p className="alert alert-success mt-3" role="status">{returnNotice}</p>}
    {returnEstimate && !receipt.exchange && !pendingExchange && !restoredExchange.error && showEstimate && <div className="mt-3"><ReturnEstimate receipt={receipt}
      options={returnEstimate} /></div>}
    {!mixed && returnEstimate && (showExchange || pendingExchange) && !restoredExchange.error && <div className="mt-3">
      <ExchangeEstimate receipt={receipt} options={returnEstimate} pending={pendingExchange} onPending={setPendingExchange} /></div>}
    {returnEstimate && <ReturnHistory receipt={receipt} options={returnEstimate}
      timeZone={receipt.timeZoneId ?? timeZone} />}
  </section>
}
