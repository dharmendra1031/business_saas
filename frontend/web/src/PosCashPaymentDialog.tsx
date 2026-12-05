import { useEffect, useRef, useState, type FormEvent } from 'react'
import { X } from 'lucide-react'
import { moneyCents } from './posMoney'
import { useLocalization } from './Localization'

export interface ExplicitPayment {
  cashAmount: number
  upiAmount: number
  tendered: number
  expectedTotal: number
  upiReceivedConfirmed: boolean
  dueDate?: string
}

interface PosCashPaymentDialogProps {
  amount: number
  cash: string
  currency: string
  lineCount: number
  busy: boolean
  error: string
  onCashChange: (value: string) => void
  onCancel: () => void
  autoOpen: boolean
  onConfirm: (openPrint: boolean, payment?: ExplicitPayment) => void
  mixed?: { cashAvailable: boolean; upiAvailable: boolean; partialAvailable: boolean; customerName?: string }
}

export default function PosCashPaymentDialog({
  amount, cash, currency, lineCount, busy, error, onCashChange, onCancel, onConfirm, autoOpen, mixed
}: PosCashPaymentDialogProps) {
  const { t } = useLocalization()
  const [cashPart, setCashPart] = useState(mixed?.cashAvailable ? amount.toFixed(2) : '0')
  const [upiPart, setUpiPart] = useState(!mixed?.cashAvailable && mixed?.upiAvailable ? amount.toFixed(2) : '0')
  const [upiConfirmed, setUpiConfirmed] = useState(false)
  const [dueDate, setDueDate] = useState('')
  const [creditConfirmed, setCreditConfirmed] = useState(false)
  const dialogRef = useRef<HTMLDivElement>(null)
  const cashRef = useRef<HTMLInputElement>(null)
  const cancelRef = useRef(onCancel)
  const busyRef = useRef(busy)
  cancelRef.current = onCancel
  busyRef.current = busy
  const receivedCents = moneyCents(cash)
  const amountCents = moneyCents(amount)
  const validCash = Number.isFinite(receivedCents) && Number.isFinite(amountCents) &&
    receivedCents >= amountCents
  const change = validCash ? (receivedCents - amountCents) / 100 : 0
  const money = (value: number) => currency + ' ' + value.toFixed(2)
  // Suggestions are tender amounts, not a claim that a denomination exists.
  const steps = currency === 'INR' ? [50, 100, 500] : [1, 5, 10]
  const quickAmounts = [...new Set(steps.map(step => Math.ceil(amount / step) * step))]
    .filter(value => value > amount && Number.isFinite(moneyCents(value)))
  const remaining = Number.isFinite(receivedCents) && Number.isFinite(amountCents) ? Math.max(0, amountCents - receivedCents) / 100 : amount

  const cashPartCents = moneyCents(cashPart)
  const upiPartCents = moneyCents(upiPart)
  const paidCents = cashPartCents + upiPartCents
  const outstandingCents = amountCents - paidCents
  const allocationValid = !!mixed && [cashPartCents, upiPartCents, receivedCents, amountCents, paidCents].every(Number.isSafeInteger) &&
    paidCents <= amountCents && receivedCents >= cashPartCents &&
    (cashPartCents > 0 ? mixed.cashAvailable : receivedCents === 0) &&
    (upiPartCents === 0 || mixed.upiAvailable && upiConfirmed) &&
    (outstandingCents === 0 || mixed.partialAvailable && !!mixed.customerName && !!dueDate && creditConfirmed)
  const canSubmit = mixed ? allocationValid : validCash
  function confirmMixed() {
    if (!allocationValid || busy) return
    onConfirm(false, { cashAmount: cashPartCents / 100, upiAmount: upiPartCents / 100,
      tendered: receivedCents / 100, expectedTotal: amountCents / 100,
      upiReceivedConfirmed: upiPartCents > 0 && upiConfirmed, ...(outstandingCents > 0 ? { dueDate } : {}) })
  }

  useEffect(() => {
    const previouslyFocused = document.activeElement instanceof HTMLElement ? document.activeElement : null
    const previousOverflow = document.body.style.overflow
    document.body.style.overflow = 'hidden'
    cashRef.current?.focus()
    cashRef.current?.select()
    function onKeyDown(event: KeyboardEvent) {
      if (event.key === 'Escape' && !busyRef.current) {
        event.preventDefault()
        cancelRef.current()
        return
      }
      if (event.key !== 'Tab') return
      const focusable = Array.from(dialogRef.current?.querySelectorAll<HTMLElement>(
        'button:not([disabled]), input:not([disabled]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex="-1"])'
      ) ?? [])
      if (!focusable.length) return
      const first = focusable[0]
      const last = focusable[focusable.length - 1]
      if (event.shiftKey && (document.activeElement === first || !dialogRef.current?.contains(document.activeElement))) {
        event.preventDefault()
        last.focus()
      } else if (!event.shiftKey && (document.activeElement === last || !dialogRef.current?.contains(document.activeElement))) {
        event.preventDefault()
        first.focus()
      }
    }
    document.addEventListener('keydown', onKeyDown)
    return () => {
      document.removeEventListener('keydown', onKeyDown)
      document.body.style.overflow = previousOverflow
      previouslyFocused?.focus()
    }
  }, [])

  function submit(event: FormEvent) {
    event.preventDefault()
    if (mixed) confirmMixed()
    else if (validCash && !busy) onConfirm(autoOpen)
  }

  return <div className="pos-modal-layer" role="presentation">
    <div className="pos-modal-backdrop" aria-hidden="true" />
    <div ref={dialogRef} className="pos-payment-dialog" role="dialog" aria-modal="true"
      aria-labelledby="pos-payment-heading" aria-describedby="pos-payment-description">
      <div className="pos-dialog-heading">
        <div><h2 id="pos-payment-heading">Complete Payment</h2>
          <p id="pos-payment-description">{mixed ? 'Payment allocation · Development' : 'Cash'} · {lineCount} {lineCount === 1 ? 'item' : 'items'}</p></div>
        <button type="button" className="pos-dialog-close" onClick={onCancel}
          disabled={busy} aria-label="Close payment and return to basket"><X size={20} /></button>
      </div>
      <form onSubmit={submit}>
        <div className="pos-dialog-body">
          {error && <div className="alert alert-danger" role="alert">{error}</div>}
          <div className="pos-dialog-total"><span>Total Payable</span><strong>{money(amount)}</strong></div>
          {mixed ? <>
            <label className="form-label" htmlFor="pos-cash-allocation">Cash payment</label>
            <input ref={cashRef} id="pos-cash-allocation" className="form-control" type="number" min="0" step="0.01"
              value={cashPart} disabled={busy || !mixed.cashAvailable}
              onFocus={event => event.currentTarget.select()} onChange={event => {
                setCashPart(event.target.value); onCashChange(event.target.value); setCreditConfirmed(false)
              }} />
            {mixed.upiAvailable && <>
              <label className="form-label mt-2" htmlFor="pos-upi-allocation">UPI payment</label>
              <input id="pos-upi-allocation" className="form-control" type="number" min="0" step="0.01"
                value={upiPart} disabled={busy} onFocus={event => event.currentTarget.select()}
                onChange={event => { setUpiPart(event.target.value); setUpiConfirmed(false); setCreditConfirmed(false) }} />
              {upiPartCents > 0 && <label className="form-check mt-2">
                <input className="form-check-input" type="checkbox" checked={upiConfirmed} disabled={busy}
                  onChange={event => setUpiConfirmed(event.target.checked)} /> Confirm UPI received (verified manually)
              </label>}
            </>}
            <label className="form-label mt-2" htmlFor="pos-mixed-tender">Cash received</label>
            <input id="pos-mixed-tender" className="form-control" type="number" min="0" step="0.01" value={cash}
              disabled={busy || !mixed.cashAvailable || cashPartCents === 0} onFocus={event => event.currentTarget.select()}
              onChange={event => onCashChange(event.target.value)} />
            <div className="pos-dialog-change"><span>Paid amount</span><strong>{Number.isSafeInteger(paidCents) ? money(paidCents / 100) : '—'}</strong></div>
            <div className="pos-dialog-change"><span>Outstanding</span><strong>{Number.isSafeInteger(outstandingCents) && outstandingCents >= 0 ? money(outstandingCents / 100) : '—'}</strong></div>
            <div className="pos-dialog-change"><span>Change to return</span><strong>{Number.isSafeInteger(receivedCents) && receivedCents >= cashPartCents ? money((receivedCents - cashPartCents) / 100) : '—'}</strong></div>
            {outstandingCents > 0 && mixed.partialAvailable && <>
              <p className="small mb-1">{mixed.customerName ? 'Customer: ' + mixed.customerName : 'Return to cart and select a credit customer.'}</p>
              <label className="form-label" htmlFor="pos-mixed-due">Credit due date</label>
              <input id="pos-mixed-due" type="date" className="form-control" value={dueDate} disabled={busy}
                onChange={event => { setDueDate(event.target.value); setCreditConfirmed(false) }} />
              <label className="form-check mt-2"><input className="form-check-input" type="checkbox"
                checked={creditConfirmed} disabled={busy || !mixed.customerName} onChange={event => setCreditConfirmed(event.target.checked)} /> Confirm remaining credit</label>
            </>}
            <p className="small text-body-secondary mb-0">Development only. No bank verification or mixed receipt printing yet.</p>
          </> : <>
          <label className="form-label" htmlFor="pos-cash-received">Cash received</label>
          <input ref={cashRef} id="pos-cash-received" className="form-control pos-dialog-cash"
            type="number" min={amount} step="0.01" inputMode="decimal" required
            value={cash} onChange={event => onCashChange(event.target.value)} disabled={busy}
            onFocus={event => event.currentTarget.select()} onClick={event => event.currentTarget.select()}
            aria-describedby="pos-cash-help" />
          <div className="pos-quick-cash" role="group" aria-label={t('pos.quickCash')}>
            <button type="button" className="btn btn-outline-secondary btn-sm" disabled={busy || !Number.isFinite(amountCents)} onClick={() => onCashChange(amount.toFixed(2))}>{t('pos.exactAmount')}</button>
            {quickAmounts.map(value => <button key={value} type="button" className="btn btn-outline-secondary btn-sm" disabled={busy} onClick={() => onCashChange(value.toFixed(2))}>{money(value)}</button>)}
          </div>
          <p id="pos-cash-help" className="pos-dialog-hint">Enter cash received (up to 2 decimals).</p>
          {cash !== '' && !Number.isFinite(receivedCents) &&
            <p className="text-danger small" role="alert">Enter a valid cash amount within the supported range.</p>}
          <div className="pos-dialog-change"><span>Change to return</span><strong>{money(change)}</strong></div>
          {cash !== '' && !validCash && Number.isFinite(receivedCents) && <div className="pos-dialog-change pos-remaining"><span>{t('pos.remainingAmount')}</span><strong>{money(remaining)}</strong></div>}
          {autoOpen && <p className="pos-dialog-hint">Save &amp; Print opens the receipt for printing.</p>}
          </>}
        </div>
        <div className="pos-dialog-footer">
          <button type="button" className="btn btn-outline-secondary" disabled={busy} onClick={onCancel}>Back to Cart</button>
          {!mixed && autoOpen && <button type="button" className="btn btn-outline-primary" disabled={busy || !validCash}
            onClick={() => onConfirm(false)}>Save Only</button>}
          <button type="submit" className="btn btn-primary" disabled={busy || !canSubmit}>
            {busy ? 'Saving…' : !mixed && autoOpen ? 'Save & Print' : 'Save Only'}
          </button>
        </div>
      </form>
    </div>
  </div>
}
