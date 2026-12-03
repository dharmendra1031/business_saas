import { useEffect, useState, type FormEvent } from 'react'
import { api, ApiResponseError, UncertainWriteError } from './api'
import { ActionButton, useActionFeedback } from './ActionFeedback'
import { useLocalization } from './Localization'

interface PricingSettings {
  allowProductPriceEditing: boolean
  preventSellingBelowCost: boolean
  enableDiscount: boolean
  discountType: string
  maximumDiscountLimit: number
}

const pricingSwitches = [
  ['allowProductPriceEditing', 'pricing.allowPriceEditing'],
  ['preventSellingBelowCost', 'pricing.preventBelowCost'],
  ['enableDiscount', 'pricing.enableDiscount'],
] as const

interface BillingSettings extends PricingSettings {
  cashSalesEnabled: boolean
  cashRegisterEnabled?: boolean
  creditSalesEnabled: boolean
  returnsEnabled?: boolean
  cashRefundEnabled?: boolean
  upiRefundEnabled?: boolean
  upiRefundAvailable?: boolean
  upiPaymentsEnabled?: boolean
  partialPaymentsEnabled?: boolean
  upiAvailable?: boolean
  partialPaymentsAvailable?: boolean
  creditAvailable: boolean
  revision: number
  salesPaused: boolean
  defaultInventoryMode?: 'StockManaged' | 'Untracked'
  inventoryModesAvailable?: boolean
}

export default function BusinessBillingSettings({ businessId, canOperate, onSaved }: {
  businessId: number; canOperate: boolean; onSaved: () => void
}) {
  const { run } = useActionFeedback()
  const { t } = useLocalization()
  const [settings, setSettings] = useState<BillingSettings | null>(null)
  const [cashEnabled, setCashEnabled] = useState(true)
  const [registerEnabled, setRegisterEnabled] = useState(true)
  const [creditEnabled, setCreditEnabled] = useState(false)
  const [returnsEnabled, setReturnsEnabled] = useState(true)
  const [cashRefundEnabled, setCashRefundEnabled] = useState(true)
  const [upiRefundEnabled, setUpiRefundEnabled] = useState(false)
  const [upiEnabled, setUpiEnabled] = useState(false)
  const [partialEnabled, setPartialEnabled] = useState(false)
  const [pricing, setPricing] = useState<PricingSettings | null>(null)
  const [inventoryMode, setInventoryMode] = useState<'StockManaged' | 'Untracked'>('StockManaged')
  const [reason, setReason] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [reload, setReload] = useState(0)
  const [needsRefresh, setNeedsRefresh] = useState(false)
  const changed = !!settings && !!pricing && (cashEnabled !== settings.cashSalesEnabled ||
    (settings.cashRegisterEnabled !== undefined && registerEnabled !== settings.cashRegisterEnabled) ||
    creditEnabled !== settings.creditSalesEnabled ||
    returnsEnabled !== (settings.returnsEnabled ?? true) ||
    upiEnabled !== (settings.upiPaymentsEnabled ?? false) ||
    partialEnabled !== (settings.partialPaymentsEnabled ?? false) ||
    upiRefundEnabled !== (settings.upiRefundEnabled ?? false) ||
    cashRefundEnabled !== (settings.cashRefundEnabled ?? true) || pricingSwitches.some(([key]) => pricing[key] !== settings[key]) ||
    pricing.discountType !== settings.discountType || pricing.maximumDiscountLimit !== settings.maximumDiscountLimit ||
    (!!settings.inventoryModesAvailable && inventoryMode !== (settings.defaultInventoryMode ?? 'StockManaged')))

  useEffect(() => {
    let active = true
    setSettings(null)
    setError('')
    setNeedsRefresh(false)
    api<BillingSettings>(`/businesses/${businessId}/billing-settings`)
      .then(result => {
        if (!active) return
        setSettings(result)
        setPricing(result)
        setCashEnabled(result.cashSalesEnabled)
        setRegisterEnabled(result.cashRegisterEnabled ?? true)
        setCreditEnabled(result.creditSalesEnabled)
        setReturnsEnabled(result.returnsEnabled ?? true)
        setCashRefundEnabled(result.cashRefundEnabled ?? true)
        setUpiRefundEnabled(result.upiRefundEnabled ?? false)
        setUpiEnabled(result.upiPaymentsEnabled ?? false)
        setPartialEnabled(result.partialPaymentsEnabled ?? false)
        setInventoryMode(result.defaultInventoryMode ?? 'StockManaged')
      })
      .catch(cause => { if (active) setError(cause instanceof Error ? cause.message : 'Unable to load settings.') })
    return () => { active = false }
  }, [businessId, reload])

  useEffect(() => { setReason('') }, [businessId])

  async function save(event: FormEvent) {
    event.preventDefault()
    if (!settings || !changed || busy || needsRefresh || !canOperate || reason.trim().length < 10) return
    setBusy(true)
    setError('')
    try {
      const result = await run('Saving billing settings…',
        'Billing preferences saved.',
        () => api<{ settings: BillingSettings }>(`/businesses/${businessId}/billing-settings`, {
          method: 'PUT',
          body: JSON.stringify({
            cashSalesEnabled: cashEnabled,
            ...(settings.cashRegisterEnabled !== undefined ? { cashRegisterEnabled: registerEnabled } : {}),
            creditSalesEnabled: creditEnabled,
            returnsEnabled, cashRefundEnabled,
            ...(settings.upiRefundEnabled !== undefined ? { upiRefundEnabled } : {}),
            ...(settings.upiPaymentsEnabled !== undefined ? { upiPaymentsEnabled: upiEnabled } : {}),
            ...(settings.partialPaymentsEnabled !== undefined ? { partialPaymentsEnabled: partialEnabled } : {}),
            allowProductPriceEditing: pricing?.allowProductPriceEditing,
            preventSellingBelowCost: pricing?.preventSellingBelowCost,
            enableDiscount: pricing?.enableDiscount,
            discountType: pricing?.discountType,
            maximumDiscountLimit: pricing?.maximumDiscountLimit,
            ...(settings.inventoryModesAvailable ? { defaultInventoryMode: inventoryMode } : {}),
            expectedRevision: settings.revision,
            reason: reason.trim()
          })
        }))
      setSettings(result.settings)
      setPricing(result.settings)
      setCashEnabled(result.settings.cashSalesEnabled)
      setRegisterEnabled(result.settings.cashRegisterEnabled ?? true)
      setCreditEnabled(result.settings.creditSalesEnabled)
      setReturnsEnabled(result.settings.returnsEnabled ?? true)
      setCashRefundEnabled(result.settings.cashRefundEnabled ?? true)
      setUpiRefundEnabled(result.settings.upiRefundEnabled ?? false)
      setUpiEnabled(result.settings.upiPaymentsEnabled ?? false)
      setPartialEnabled(result.settings.partialPaymentsEnabled ?? false)
      setInventoryMode(result.settings.defaultInventoryMode ?? 'StockManaged')
      setReason('')
      onSaved()
    } catch (cause) {
      if (cause instanceof ApiResponseError && cause.code === 'CREDIT_NOT_RELEASED') {
        setSettings({ ...settings, creditAvailable: false })
        setCreditEnabled(settings.creditSalesEnabled)
      }
      // A stale revision or a lost write response must be reconciled before retry.
      // The shared popup reports the error; do not duplicate it in this form.
      if (cause instanceof UncertainWriteError ||
          (cause instanceof ApiResponseError && cause.code === 'BILLING_SETTINGS_CHANGED'))
        setNeedsRefresh(true)
    } finally {
      setBusy(false)
    }
  }

  return <form onSubmit={event => void save(event)} aria-label="Billing & Payments settings">
    {error && <div role="alert" className="alert alert-danger">
      {error}{' '}<button type="button" className="btn btn-link p-0"
        onClick={() => setReload(x => x + 1)}>Reload settings</button>
    </div>}
    {!settings ? !error && <p role="status">Loading saved payment preferences…</p> : <>
      {needsRefresh && <div role="status" className="alert alert-warning">
        The saved setting may have changed. Review the latest value before saving again.
        <button type="button" className="btn btn-outline-secondary btn-sm ms-2"
          onClick={() => setReload(value => value + 1)}>
          Reload settings (reset selection)
        </button>
      </div>}
      <div className="form-check form-switch mb-3">
        <input id="billing-cash-toggle" className="form-check-input" type="checkbox"
          checked={cashEnabled} disabled={!canOperate || busy}
          onChange={event => setCashEnabled(event.target.checked)} />
        <label htmlFor="billing-cash-toggle" className="form-check-label">
          <strong>Cash sales</strong>
          <span className="d-block small text-body-secondary">Allow new cash checkout at the POS. Existing receipts remain accessible.</span>
        </label>
      </div>
      {settings.cashRegisterEnabled !== undefined && <div className="form-check form-switch mb-3">
        <input id="billing-register-toggle" className="form-check-input" type="checkbox"
          checked={registerEnabled} disabled={!canOperate || busy || needsRefresh}
          onChange={event => setRegisterEnabled(event.target.checked)} />
        <label htmlFor="billing-register-toggle" className="form-check-label">
          <strong>{t('register.enabled')}</strong>
          <span className="d-block small text-body-secondary">{t('register.settingHelp')}</span>
        </label>
        {!registerEnabled && <p className="small text-body-secondary mb-0">{t('register.offHelp')}</p>}
      </div>}
      <div className="form-check form-switch mb-3">
        <input id="billing-credit-toggle" className="form-check-input" type="checkbox"
          checked={creditEnabled}
          disabled={!canOperate || busy || (!settings.creditAvailable && !creditEnabled)}
          aria-describedby="billing-credit-help" onChange={event => setCreditEnabled(event.target.checked)} />
        <label htmlFor="billing-credit-toggle" className="form-check-label">
          <strong>Customer Credit / Udhar</strong>
        </label>
        <p id="billing-credit-help" className="small text-body-secondary mb-0">
          {settings.creditAvailable
            ? 'Allow Owner credit checkout for customers with approved limits. Existing collections remain accessible when new credit is off.'
            : creditEnabled
              ? 'Your credit preference is saved. Credit checkout is unavailable until both release gates are active.'
              : 'Credit checkout requires both sales and collection release gates.'}
        </p>
      </div>
      {!cashEnabled && !(creditEnabled && settings.creditAvailable) && <p className="alert alert-warning" role="status">
        New checkout will be paused. You can switch Cash back on later; old receipts are retained.
      </p>}
      {!cashEnabled && creditEnabled && settings.creditAvailable && <p className="alert alert-warning" role="status">
        Cash checkout is off. Only the Owner can post credit sales.
      </p>}
      {settings.upiPaymentsEnabled !== undefined && <fieldset className="mb-3" disabled={!canOperate || busy || needsRefresh}>
        <legend className="fs-6 fw-semibold">{t('payment.preferences')}</legend>
        <div className="form-check form-switch mb-2">
          <input id="billing-upi-toggle" className="form-check-input" type="checkbox" checked={upiEnabled}
            onChange={event => setUpiEnabled(event.target.checked)} />
          <label htmlFor="billing-upi-toggle" className="form-check-label">{t('payment.upi')}</label>
          {!settings.upiAvailable && <span className="d-block small text-body-secondary">{t('payment.pendingRelease')}</span>}
        </div>
        <div className="form-check form-switch mb-2">
          <input id="billing-partial-toggle" className="form-check-input" type="checkbox" checked={partialEnabled}
            onChange={event => setPartialEnabled(event.target.checked)} />
          <label htmlFor="billing-partial-toggle" className="form-check-label">{t('payment.partial')}</label>
          {!settings.partialPaymentsAvailable && <span className="d-block small text-body-secondary">{t('payment.pendingRelease')}</span>}
        </div>
      </fieldset>}
      {settings.returnsEnabled !== undefined && <fieldset className="mb-3" disabled={!canOperate || busy || needsRefresh}>
        <legend className="fs-6 fw-semibold">{t('refund.settings')}</legend>
        <div className="form-check form-switch mb-2">
          <input id="billing-returns-toggle" className="form-check-input" type="checkbox" checked={returnsEnabled}
            onChange={event => setReturnsEnabled(event.target.checked)} />
          <label htmlFor="billing-returns-toggle" className="form-check-label">{t('refund.enable')}</label>
        </div>
        <div className="form-check form-switch mb-2">
          <input id="billing-cash-refund-toggle" className="form-check-input" type="checkbox" checked={cashRefundEnabled}
            disabled={!returnsEnabled} onChange={event => setCashRefundEnabled(event.target.checked)} />
          <label htmlFor="billing-cash-refund-toggle" className="form-check-label">{t('refund.cash')}</label>
        </div>
        {settings.upiRefundEnabled !== undefined && <div className="form-check form-switch mb-2">
          <input id="billing-upi-refund-toggle" className="form-check-input" type="checkbox" checked={upiRefundEnabled}
            disabled={!returnsEnabled} onChange={event => setUpiRefundEnabled(event.target.checked)} />
          <label htmlFor="billing-upi-refund-toggle" className="form-check-label">{t('refund.upi')}</label>
          {!settings.upiRefundAvailable && <span className="d-block small text-body-secondary">{t('refund.pendingRelease')}</span>}
        </div>}
        <p className="small text-body-secondary mb-0">{t('refund.settingsHelp')}</p>
      </fieldset>}
      {settings.inventoryModesAvailable && <fieldset className="mb-3" disabled={!canOperate || busy || needsRefresh}>
        <legend className="fs-6 fw-semibold">{t('inventory.title')}</legend>
        <label htmlFor="billing-inventory-mode" className="form-label">{t('inventory.defaultForNew')}</label>
        <select id="billing-inventory-mode" className="form-select" value={inventoryMode}
          onChange={event => setInventoryMode(event.target.value === 'Untracked' ? 'Untracked' : 'StockManaged')}>
          <option value="StockManaged">{t('inventory.managed')}</option>
          <option value="Untracked">{t('inventory.untracked')}</option>
        </select>
        <p className="small text-body-secondary">{t('inventory.defaultHelp')}</p>
      </fieldset>}
      {pricing && <fieldset className="mb-3" disabled={!canOperate || busy}>
        <legend className="fs-6 fw-semibold">{t('pricing.title')}</legend>
        {pricingSwitches.map(([key, label]) => <div className="form-check form-switch mb-2" key={key}>
          <input id={key} type="checkbox" className="form-check-input" checked={pricing[key]}
            onChange={event => setPricing({ ...pricing, [key]: event.target.checked })} />
          <label htmlFor={key} className="form-check-label">{t(label)}</label>
        </div>)}
        {pricing.enableDiscount && <div className="row g-2">
          <div className="col-12 col-sm-6">
            <label className="form-label" htmlFor="billing-discount-type">{t('pricing.discountType')}</label>
            <select className="form-select" id="billing-discount-type" value={pricing.discountType}
              onChange={event => setPricing({ ...pricing, discountType: event.target.value })}>
              <option value="FixedAmount">{t('pricing.fixedAmount')}</option>
              <option value="TotalBillPercentage">{t('pricing.billPercentage')}</option>
              <option value="GrossProfitPercentage">{t('pricing.grossProfitPercentage')}</option>
            </select>
          </div>
          <div className="col-12 col-sm-6">
            <label className="form-label" htmlFor="billing-discount-limit">{t('pricing.discountLimit')}</label>
            <input className="form-control" id="billing-discount-limit" type="number" required min="0" step="0.01"
              max={pricing.discountType === 'FixedAmount' ? undefined : 100} value={pricing.maximumDiscountLimit}
              onChange={event => setPricing({ ...pricing, maximumDiscountLimit: Number(event.target.value) })} />
          </div>
        </div>}
      </fieldset>}
      <label className="form-label" htmlFor="billing-change-reason">{t('pricing.changeReason')}</label>
      <textarea className="form-control mb-3" id="billing-change-reason" rows={2}
        maxLength={200} minLength={10} value={reason}
        onChange={event => setReason(event.target.value)} disabled={!canOperate || busy}
        placeholder="Why are you changing the store billing settings?" />
      <ActionButton busy={busy} disabled={!changed || needsRefresh || !canOperate || reason.trim().length < 10}>
        {t('pricing.save')}
      </ActionButton>
      {!canOperate && <p className="small text-body-secondary mt-2">
        Changes are unavailable while your business subscription is inactive.
      </p>}
    </>}
  </form>
}
