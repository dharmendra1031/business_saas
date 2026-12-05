import { useEffect, useLayoutEffect, useRef, useState, type FormEvent } from 'react'
import { createPortal } from 'react-dom'
import { ArrowLeft, ArrowRight, Banknote, Check, Minus, Package, Plus, ReceiptText, Search, ShoppingBag, Trash2 } from 'lucide-react'
import PosCashPaymentDialog, { type ExplicitPayment } from './PosCashPaymentDialog'
import CashRegisterOpening, { type CurrentRegister } from './CashRegisterOpening'
import LookupDialog, { MasterLookup } from './LookupDialog'
import { maxExactCents, moneyCents } from './posMoney'
import { baseQuantity } from './stockQuantity'
import CashReceipt, { type Receipt } from './CashReceipt'
import PosReturnCart, { readPosReturnTarget } from './PosReturnCart'
import { ActionButton } from './ActionFeedback'
import { useLocalization } from './Localization'
import { api, ApiResponseError, operationKey, post, SessionExpiredError, UncertainWriteError, type RetailDashboard } from './api'

type InventoryMode = 'StockManaged' | 'Untracked'
interface SaleUnit { unitId: number; unitCode: string; factor: number; salePrice: number }
interface Product {
  id: number; name: string; sku: string; barcode: string | null; salePrice: number; available: number;
  imageUrl?: string | null
  inventoryMode?: InventoryMode
  unitCode?: string | null
  conversions?: SaleUnit[]
}
interface Line { productId: number; name: string; quantity: number; expectedUnitPrice: number;
  unitCode?: string | null; available?: number
  unitId?: number; expectedFactor?: number; baseUnitCode?: string | null; basePrice?: number;
  expectedBaseUnitCode?: string | null;
  expectedInventoryMode?: InventoryMode;
  editedUnitPrice?: number;
  conversions?: SaleUnit[] }
interface PricingInput { pricingRevision?: number; discountAmount?: number }
interface PricingOptions { pricingRevision: number; allowProductPriceEditing: boolean; enableDiscount: boolean; requiresQuote: boolean; upiAvailable?: boolean; partialPaymentsAvailable?: boolean }
interface SaleRequest extends PricingInput { locationId: number; requestKey: string; tendered: number; lines: Line[]; customerId?: number | null; dueDate?: string; cashAmount?: number; upiAmount?: number; expectedTotal?: number; upiReceivedConfirmed?: boolean }
interface SaleCustomer { id: number; name: string; phone: string }
interface HeldItem {
  productId: number; quantity: number; expectedUnitPrice: number
  unitId?: number | null; expectedFactor?: number | null; expectedBaseUnitCode?: string | null
  editedUnitPrice?: number | null
  expectedInventoryMode?: InventoryMode | null
}
interface HeldSummary { id: number; locationId: number; customerId: number | null; total: number; createdAtUtc: string; status: string }
interface HeldResult extends HeldSummary, PricingInput {
  requestKey: string; resolutionKey?: string; items: HeldItem[]; products?: Product[]; customer?: SaleCustomer | null
}
type HeldOperation =
  | ({ kind: 'hold'; locationId: number; requestKey: string; customerId: number | null; items: HeldItem[] } & PricingInput)
  | { kind: 'resume' | 'cancel'; locationId: number; requestKey: string; id: number }
interface HeldLocal {
  operation?: HeldOperation
  active?: { locationId: number; basket: Line[]; customer: SaleCustomer | null; reviewProductIds?: number[]; discountAmount?: number }
}

function readHeldLocal(key: string): HeldLocal {
  try {
    const raw = sessionStorage.getItem(key)
    if (!raw) return {}
    const result = JSON.parse(raw) as HeldLocal
    if (!result || typeof result !== 'object') throw new Error()
    if (result.operation && (!['hold', 'resume', 'cancel'].includes(result.operation.kind) ||
      !Number.isSafeInteger(result.operation.locationId) || result.operation.locationId <= 0 ||
      !/^[a-f0-9]{32}$/.test(result.operation.requestKey))) throw new Error()
    if (result.active?.reviewProductIds !== undefined && (!Array.isArray(result.active.reviewProductIds) || result.active.reviewProductIds.some(id => !Number.isSafeInteger(id) || id <= 0))) throw new Error()
    if (result.active && (!Array.isArray(result.active.basket) || result.active.basket.length > 100 ||
      !Number.isSafeInteger(result.active.locationId) || result.active.basket.some(line =>
        !Number.isSafeInteger(line.productId) || stockQuantity(line) === null ||
        !Number.isFinite(moneyCents(line.expectedUnitPrice))))) throw new Error()
    return result
  } catch { return {} }
}

interface ReceiptHistory {
  items: Pick<Receipt, 'id' | 'total' | 'currencyCode' | 'postedAtUtc'>[]
  hasMore: boolean
}

function validQuantity(value: number): boolean {
  return Number.isFinite(value) && value >= 0.001 && value <= 1000000 &&
    Math.abs(Math.round(value * 1000) - value * 1000) < 0.000001
}

function stockQuantity(line: Line, quantity = line.quantity): number | null {
  return validQuantity(quantity) ? baseQuantity(quantity, line.expectedFactor ?? 1) : null
}

function lineKey(line: Line): string {
  return `${line.productId}:${line.unitId ?? 0}`
}

function basketStock(basket: Line[], productId: number, except?: Line): number {
  return basket.reduce((sum, line) => line.productId === productId && (!except || lineKey(line) !== lineKey(except))
    ? sum + Math.round((stockQuantity(line) ?? 0) * 1000) : sum, 0) / 1000
}

function lineAmountCents(line: Line): number {
  const cents = moneyCents(line.editedUnitPrice ?? line.expectedUnitPrice)
  if (!validQuantity(line.quantity) || !Number.isFinite(cents)) return NaN
  // Quantity has at most three decimals. Integer arithmetic matches the server's
  // positive decimal midpoint rounding without a floating-point half-cent error.
  const amount = (BigInt(cents) * BigInt(Math.round(line.quantity * 1000)) + 500n) / 1000n
  return amount <= BigInt(maxExactCents) ? Number(amount) : NaN
}

function matchesAllocation(receipt: Receipt, request: SaleRequest): boolean {
  if (request.cashAmount === undefined) return receipt.paymentMethod === (request.dueDate ? 'Credit' : 'Cash')
  const cash = moneyCents(request.cashAmount)
  const upi = moneyCents(request.upiAmount ?? NaN)
  const method = upi > 0 ? request.dueDate || cash > 0 ? 'Mixed' : 'UPI' : request.dueDate ? cash > 0 ? 'Mixed' : 'Credit' : 'Cash'
  return receipt.paymentMethod === method && moneyCents(receipt.initialCashAmount ?? NaN) === cash &&
    moneyCents(receipt.initialUpiAmount ?? NaN) === upi
}

// A successful HTTP response is not sufficient evidence that this cash sale was saved.
function matchesCashReceipt(receipt: Receipt, request: SaleRequest, businessId: number, currencyCode: string): boolean {
  const expectedTotal = request.lines.reduce((sum, line) => sum + lineAmountCents(line), 0) -
    moneyCents(request.discountAmount ?? 0)
  return !!receipt && Number.isSafeInteger(receipt.id) && receipt.id > 0 &&
    matchesAllocation(receipt, request) && receipt.businessId === businessId &&
    receipt.locationId === request.locationId && receipt.requestKey === request.requestKey &&
    receipt.currencyCode === currencyCode && Number.isSafeInteger(expectedTotal) && expectedTotal >= 0 &&
    moneyCents(receipt.total) === expectedTotal && moneyCents(receipt.tendered) === moneyCents(request.tendered) &&
    (receipt.customerId ?? null) === (request.customerId ?? null) &&
    Array.isArray(receipt.lines) && receipt.lines.length === request.lines.length
}

function matchesCreditReceipt(receipt: Receipt, request: SaleRequest, businessId: number, currencyCode: string): boolean {
  const expectedTotal = request.lines.reduce((sum, line) => sum + lineAmountCents(line), 0) -
    moneyCents(request.discountAmount ?? 0)
  return !!receipt && Number.isSafeInteger(receipt.id) && receipt.id > 0 &&
    matchesAllocation(receipt, request) && receipt.businessId === businessId &&
    receipt.locationId === request.locationId && receipt.requestKey === request.requestKey &&
    receipt.currencyCode === currencyCode && receipt.customerId === request.customerId &&
    receipt.creditDueDate === request.dueDate && Number.isSafeInteger(expectedTotal) && expectedTotal >= 0 &&
    moneyCents(receipt.total) === expectedTotal && moneyCents(receipt.tendered) === moneyCents(request.tendered) &&
    Array.isArray(receipt.lines) && receipt.lines.length === request.lines.length
}

function restore(key: string): SaleRequest | null {
  let raw: string | null
  try { raw = sessionStorage.getItem(key) } catch { return null }
  if (!raw) return null
  try {
    const saved = JSON.parse(raw)
    if (!saved || !Number.isSafeInteger(saved.locationId) || saved.locationId < 1 ||
      typeof saved.requestKey !== 'string' || !saved.requestKey ||
      !Number.isFinite(saved.tendered) || saved.tendered < 0) throw new Error('Invalid checkout')
    // Recover a single-product checkout started before baskets were introduced.
    const lines = Array.isArray(saved.lines) ? saved.lines : [{
      productId: saved.productId, name: 'Product #' + saved.productId,
      quantity: saved.quantity, expectedUnitPrice: saved.expectedUnitPrice
    }]
    if (!lines.length || lines.length > 100 || lines.some((line: Line) =>
      !Number.isSafeInteger(line.productId) || line.productId < 1 ||
      typeof line.name !== 'string' || stockQuantity(line) === null ||
      (line.unitId == null) !== (line.expectedFactor == null) ||
      (line.unitId != null && (!Number.isSafeInteger(line.unitId) || line.unitId <= 0)) ||
      !Number.isFinite(moneyCents(line.expectedUnitPrice))))
      throw new Error('Invalid checkout lines')
    if (saved.customerId != null && (!Number.isSafeInteger(saved.customerId) || saved.customerId < 1)) throw new Error('Invalid checkout customer')
    const explicit = ['cashAmount', 'upiAmount', 'expectedTotal', 'upiReceivedConfirmed'].some(field => saved[field] !== undefined)
    if (explicit) {
      const cash = moneyCents(saved.cashAmount), upi = moneyCents(saved.upiAmount), total = moneyCents(saved.expectedTotal)
      if (![cash, upi, total, cash + upi].every(Number.isSafeInteger) || cash + upi > total ||
        moneyCents(saved.tendered) < cash || saved.upiReceivedConfirmed !== (upi > 0) ||
        !!saved.dueDate !== (cash + upi < total)) throw new Error('Invalid payment allocation')
    }
    if (saved.dueDate !== undefined && (!/^\d{4}-\d{2}-\d{2}$/.test(saved.dueDate) ||
      !saved.customerId || (!explicit && saved.tendered !== 0))) throw new Error('Invalid credit checkout')
    return { locationId: saved.locationId, requestKey: saved.requestKey, tendered: saved.tendered, lines, customerId: saved.customerId ?? null,
      pricingRevision: saved.pricingRevision, discountAmount: saved.discountAmount,
      ...(saved.dueDate ? { dueDate: saved.dueDate } : {}),
      ...(explicit ? { cashAmount: saved.cashAmount, upiAmount: saved.upiAmount,
        expectedTotal: saved.expectedTotal, upiReceivedConfirmed: saved.upiReceivedConfirmed } : {}) }
  } catch {
    try { sessionStorage.removeItem(key) } catch { /* Storage may be unavailable. */ }
    return null
  }
}

export default function CashCheckout({ userId, dashboard, posHeader, onExit }: {
  userId: number; dashboard: RetailDashboard; posHeader: HTMLDivElement | null; onExit: () => void
}) {
  const { t } = useLocalization()
  const { business, locations } = dashboard
  const cashAvailable = dashboard.cashPaymentEnabled !== false
  const creditAvailable = dashboard.roleCode === 'Owner' && dashboard.creditPaymentEnabled === true
  const saleAvailable = cashAvailable || creditAvailable
  const creditBase = `/businesses/${business.id}/credit-sales`
  const key = `cash-checkout:${userId}:${business.id}`
  const base = `/businesses/${business.id}/cash-sales`
  const returnKey = `pos-return:${userId}:${business.id}`
  const [returnInitial] = useState(() => readPosReturnTarget(returnKey))
  const [returnMode, setReturnMode] = useState(!!returnInitial.target && dashboard.roleCode === 'Owner')
  const [returnBlocked, setReturnBlocked] = useState(!!returnInitial.target)
  const [pending, setPending] = useState(() => restore(key))
  const heldKey = 'held-bill:' + userId + ':' + business.id
  const heldBase = '/businesses/' + business.id + '/held-bills'
  const [heldInitial] = useState(() => readHeldLocal(heldKey))
  const [heldOperation, setHeldOperation] = useState<HeldOperation | null>(heldInitial.operation ?? null)
  const [resumedDraft, setResumedDraft] = useState(!!heldInitial.active && !pending)
  const [heldOpen, setHeldOpen] = useState(false)
  const [heldList, setHeldList] = useState<HeldSummary[] | null>(null)
  const [heldError, setHeldError] = useState('')
  const heldDialog = useRef<HTMLDialogElement>(null)
  const [registerRejected, setRegisterRejected] = useState(false)
  const [registerRefresh, setRegisterRefresh] = useState(0)
  const registerRequired = dashboard.cashRegisterRequired === true || registerRejected
  const [method, setMethod] = useState<'Cash' | 'Credit'>(() => pending?.dueDate || (!cashAvailable && creditAvailable) ? 'Credit' : 'Cash')
  const [dueDate, setDueDate] = useState('')
  const [creditConfirmed, setCreditConfirmed] = useState(false)
  const [lookupState, setLookupState] = useState<'checking' | 'missing' | 'unknown'>('checking')
  const [refresh, setRefresh] = useState(0)
  const [receipt, setReceipt] = useState<Receipt | null>(null)
  const [printNotice, setPrintNotice] = useState('')
  const [locationId, setLocation] = useState(pending?.locationId ??
    heldInitial.operation?.locationId ?? heldInitial.active?.locationId ?? returnInitial.target?.locationId ?? locations[0]?.id ?? 0)
  const [customer, setCustomer] = useState<SaleCustomer | null>(() => pending?.customerId
    ? { id: pending.customerId, name: `Customer #${pending.customerId}`, phone: '' } : !pending ? heldInitial.active?.customer ?? null : null)
  const [customerOpen, setCustomerOpen] = useState(false)
  const [newCustomerOpen, setNewCustomerOpen] = useState(false)
  const [newCustomer, setNewCustomer] = useState({ name: '', phone: '', email: '' })
  const [customerSaving, setCustomerSaving] = useState(false)
  const [customerError, setCustomerError] = useState('')
  const [customerNeedsReview, setCustomerNeedsReview] = useState(false)
  const customerDialog = useRef<HTMLDialogElement>(null)
  const customerWrite = useRef(false)
  const canCreateCustomer = dashboard.canOperate && ['Owner', 'Manager'].includes(dashboard.roleCode)
  const [productOpen, setProductOpen] = useState(false)
  const [customerSearch, setCustomerSearch] = useState('')
  const [customerResults, setCustomerResults] = useState<SaleCustomer[]>([])
  const [customerStatus, setCustomerStatus] = useState('')
  const [basket, setBasket] = useState<Line[]>(pending?.lines ?? heldInitial.active?.basket ?? [])
  const [discountInput, setDiscountInput] = useState(String(pending?.discountAmount ?? heldInitial.active?.discountAmount ??
    (heldInitial.operation?.kind === 'hold' ? heldInitial.operation.discountAmount : undefined) ?? ''))
  const [pricingRefresh, setPricingRefresh] = useState(0)
  const [pricingOptions, setPricingOptions] = useState<(PricingOptions & { locationId: number }) | null>(null)
  const [pricingLoadError, setPricingLoadError] = useState('')
  const [quote, setQuote] = useState<{ key: string; maximumDiscount: number; error: string } | null>(null)
  const [reviewProductIds, setReviewProductIds] = useState<number[]>(heldInitial.active?.reviewProductIds ?? [])
  const [receiptNumber, setReceiptNumber] = useState('')
  const [historyPage, setHistoryPage] = useState(0)
  const [history, setHistory] = useState<ReceiptHistory | null>(null)
  const [historyError, setHistoryError] = useState(false)
  const [historyRetry, setHistoryRetry] = useState(0)
  const validReceiptNumber = /^\d{1,19}$/.test(receiptNumber.trim()) && /[1-9]/.test(receiptNumber)
  const needsReview = basket.some(line => reviewProductIds.includes(line.productId))
  const [search, setSearchValue] = useState('')
  const [cataloguePage, setCataloguePage] = useState(1)
  const [categoryId, setCategoryId] = useState<number | null>(null)
  const [categoryOpen, setCategoryOpen] = useState(false)
  const [categories, setCategories] = useState<{ id: number; name: string }[] | null>(null)
  const [categoryError, setCategoryError] = useState(false)
  function setSearch(value: string) { setSearchValue(value); setCataloguePage(1) }
  const [products, setProducts] = useState<Product[]>([])
  const [catalogueView, setCatalogueView] = useState<'grid' | 'list'>('grid')
  const basketPanel = useRef<HTMLElement>(null)
  const [productsLoading, setProductsLoading] = useState(false)
  const [showPayment, setShowPayment] = useState(false)
  const [mixedPayment, setMixedPayment] = useState(false)
  const [clearArmed, setClearArmed] = useState(false)
  const [exitArmed, setExitArmed] = useState(false)
  const [scanBusy, setScanBusy] = useState(false)
  const [cash, setCash] = useState(pending ? String(pending.tendered) : '')
  const [error, setError] = useState('')
  const [hint, setHint] = useState('')
  const [busy, setBusy] = useState(false)
  const lock = useRef(false)
  const scanLock = useRef(false)
  const searchInput = useRef<HTMLInputElement>(null)
  const checkoutButton = useRef<HTMLButtonElement>(null)
  const lineAmounts = basket.map(lineAmountCents)
  const subtotalCents = lineAmounts.reduce((sum, amount) => sum + amount, 0)
  const pricing = pricingOptions?.locationId === locationId ? pricingOptions : null
  const mixedAvailable = dashboard.roleCode === 'Owner' && !!(pricing?.upiAvailable || pricing?.partialPaymentsAvailable && creditAvailable)
  const discountCents = moneyCents(discountInput || '0')
  const totalCents = subtotalCents - discountCents
  const hasUnsupportedAmount = !Number.isSafeInteger(subtotalCents) || subtotalCents > maxExactCents
  const total = hasUnsupportedAmount ? NaN : totalCents / 100
  // BuildSaleLines checks the original catalogue amount before applying price edits.
  const hasZeroValueLine = basket.some(line => lineAmountCents({ ...line, editedUnitPrice: undefined }) === 0)
  const quoteKey = JSON.stringify({ locationId, pricingRevision: pricing?.pricingRevision,
    lines: basket.map(({ productId, quantity, expectedUnitPrice, unitId, expectedFactor, expectedBaseUnitCode, expectedInventoryMode, editedUnitPrice }) =>
      ({ productId, quantity, expectedUnitPrice, unitId, expectedFactor, expectedBaseUnitCode, expectedInventoryMode, editedUnitPrice })) })
  const currentQuote = quote?.key === quoteKey ? quote : null
  const invalidDiscount = !Number.isFinite(discountCents) ||
    (discountCents > 0 && (!pricing?.enableDiscount || !currentQuote || discountCents > moneyCents(currentQuote.maximumDiscount)))
  const invalidEditedPrice = !!pricing && !pricing.allowProductPriceEditing && basket.some(line => line.editedUnitPrice != null)
  const pricingBlocked = !pricing || !!pricingLoadError || invalidDiscount || invalidEditedPrice ||
    (!!pricing?.requiresQuote && (!currentQuote || !!currentQuote.error))

  useEffect(() => {
    if (!locationId || pending || returnMode) return
    const controller = new AbortController()
    setPricingOptions(null)
    setPricingLoadError('')
    api<PricingOptions>(`${base}/pricing?locationId=${locationId}`, { signal: controller.signal })
      .then(options => {
        if (controller.signal.aborted) return
        if (!options || !Number.isSafeInteger(options.pricingRevision) ||
          typeof options.allowProductPriceEditing !== 'boolean' ||
          typeof options.enableDiscount !== 'boolean' || typeof options.requiresQuote !== 'boolean' ||
          (options.enableDiscount && !options.requiresQuote)) {
          setPricingLoadError('Pricing settings response is invalid. Check that the frontend and API versions match.')
          return
        }
        setPricingOptions({ ...options, locationId })
      })
      .catch(cause => {
        if (controller.signal.aborted || cause instanceof SessionExpiredError) return
        setPricingLoadError(cause instanceof ApiResponseError
          ? 'Unable to load pricing settings (HTTP ' + cause.status + ').'
          : 'Unable to connect to the pricing service.')
      })
    return () => controller.abort()
  }, [base, locationId, pending, pricingRefresh, returnMode])

  useEffect(() => {
    if (!pricing?.requiresQuote || !basket.length || pending || needsReview) return
    const controller = new AbortController()
    const timeout = window.setTimeout(() => {
      api<{ maximumDiscount: number }>(base + '/pricing-quote', {
        method: 'POST', body: quoteKey, signal: controller.signal
      }).then(result => {
        if (controller.signal.aborted) return
        if (!result || typeof result.maximumDiscount !== 'number' ||
          !Number.isFinite(moneyCents(result.maximumDiscount))) {
          setQuote({ key: quoteKey, maximumDiscount: 0, error: 'Pricing quote response is invalid. Refresh pricing before continuing.' })
          return
        }
        setQuote({ key: quoteKey, maximumDiscount: result.maximumDiscount, error: '' })
      }).catch(cause => {
        if (!controller.signal.aborted && !(cause instanceof SessionExpiredError))
          setQuote({ key: quoteKey, maximumDiscount: 0, error: cause instanceof Error ? cause.message : 'Pricing check failed.' })
      })
    }, 180)
    return () => { window.clearTimeout(timeout); controller.abort() }
  }, [base, pricing?.requiresQuote, quoteKey, basket.length, pending, needsReview, pricingRefresh])

  useEffect(() => { if (!basket.length) setDiscountInput('') }, [basket.length])

  // Resumed baskets are not pending payment requests. Keep a tab-local recovery copy.
  useEffect(() => {
    if (!resumedDraft || heldOperation || pending || receipt) return
    try { sessionStorage.setItem(heldKey, JSON.stringify({ active: { locationId, basket, customer, reviewProductIds,
      discountAmount: discountCents / 100 } })) }
    catch { setHeldError('Unable to save the resumed basket in this browser. Keep this tab open.') }
  }, [resumedDraft, heldOperation, pending, receipt, heldKey, locationId, basket, customer, reviewProductIds, discountCents])

  useLayoutEffect(() => {
    if (!heldOpen) return
    const dialog = heldDialog.current
    if (!heldOperation) dialog?.showModal()
    return () => dialog?.close()
  }, [heldOpen, heldOperation])

  useEffect(() => {
    if (!heldOpen || heldOperation || busy) return
    const controller = new AbortController()
    setHeldList(null)
    api<HeldSummary[]>(heldBase + '?locationId=' + locationId, { signal: controller.signal })
      .then(rows => { if (!controller.signal.aborted) setHeldList(rows) })
      .catch(cause => { if (!controller.signal.aborted) setHeldError(cause instanceof Error ? cause.message : 'Unable to load held bills.') })
    return () => controller.abort()
  }, [heldOpen, heldOperation, busy, heldBase, locationId])

  // Confirmation applies to the currently selected customer, basket and location.
  useEffect(() => { setCreditConfirmed(false) }, [basket, customer, locationId, discountCents])
  const money = (amount: number) => Number.isFinite(amount)
    ? (business.currencyCode === 'INR' ? '₹' : business.currencyCode + ' ') + amount.toFixed(2) : '—'

  useEffect(() => {
    if (!historyPage || !locationId || pending || receipt) return
    const controller = new AbortController()
    setHistory(null)
    setHistoryError(false)
    api<ReceiptHistory>(`${base}/receipts?locationId=${locationId}&page=${historyPage}`, { signal: controller.signal })
      .then(result => { if (!controller.signal.aborted) setHistory(result) })
      .catch(() => { if (!controller.signal.aborted) setHistoryError(true) })
    return () => controller.abort()
  }, [base, historyPage, historyRetry, locationId, pending, receipt])

  useEffect(() => {
    if (!pending || receipt || busy) return
    const controller = new AbortController()
    setLookupState('checking')
    const query = new URLSearchParams({ locationId: String(pending.locationId), requestKey: pending.requestKey })
    api<Receipt>((pending.dueDate ? creditBase : base) + '/receipt?' + query, { signal: controller.signal })
      .then(result => {
        if (pending.dueDate ? !matchesCreditReceipt(result, pending, business.id, business.currencyCode) : !matchesCashReceipt(result, pending, business.id, business.currencyCode))
          throw new Error('Saved sale response could not be verified.')
        if (!controller.signal.aborted) { setReceipt(result); setError('') }
      })
      .catch(cause => {
        if (controller.signal.aborted) return
        setLookupState(cause instanceof ApiResponseError && cause.status === 404 ? 'missing' : 'unknown')
      })
    return () => controller.abort()
  }, [base, creditBase, pending, refresh, receipt, busy, business.id, business.currencyCode])

  useEffect(() => {
    if (!locationId || !dashboard.canOperate || pending || receipt || scanBusy || historyPage || returnMode) return
    const controller = new AbortController()
    setProducts([])
    setProductsLoading(true)
    setHint('')
    const timer = setTimeout(() => {
      const query = new URLSearchParams({ locationId: String(locationId), search })
      if (cataloguePage > 1) query.set('page', String(cataloguePage))
      if (categoryId !== null) query.set('categoryId', String(categoryId))
      api<Product[]>(`${base}/products?${query}`,
        { signal: controller.signal })
        .then(items => {
          if (controller.signal.aborted) return
          setProducts(items)
          setProductsLoading(false)
          setHint(items.length ? '' : 'No eligible products found.')
        }).catch(cause => { if (!controller.signal.aborted) { setProductsLoading(false); setHint(cause instanceof Error ? cause.message : 'Unable to load products.') } })
    }, 200)
    return () => { clearTimeout(timer); controller.abort() }
  }, [base, search, locationId, dashboard.canOperate, pending, receipt, scanBusy, historyPage, cataloguePage, categoryId, returnMode])

  useEffect(() => {
    if (!categoryOpen || !locationId || !dashboard.canOperate || pending || receipt) return
    const controller = new AbortController()
    setCategories(null); setCategoryError(false)
    api<{ id: number; name: string }[]>(`${base}/catalogue-categories?locationId=${locationId}`, { signal: controller.signal })
      .then(items => { if (!controller.signal.aborted) setCategories(items) })
      .catch(() => { if (!controller.signal.aborted) setCategoryError(true) })
    return () => controller.abort()
  }, [base, categoryOpen, locationId, dashboard.canOperate, pending, receipt])

  useEffect(() => {
    if (!customerOpen || pending || receipt || !locationId || !dashboard.canOperate) return
    const controller = new AbortController()
    setCustomerResults([])
    const term = customerSearch.trim()
    if (term.length < 2) { setCustomerStatus('Enter at least two characters.'); return }
    setCustomerStatus('Searching customers…')
    const timer = setTimeout(() => {
      api<SaleCustomer[]>(base + '/customers?' + new URLSearchParams({ locationId: String(locationId), search: term }), { signal: controller.signal })
        .then(result => {
          if (!controller.signal.aborted) { setCustomerResults(result); setCustomerStatus(result.length ? '' : 'No matching active customer.') }
        }).catch(() => { if (!controller.signal.aborted) setCustomerStatus('Unable to search customers. Edit the search to retry.') })
    }, 200)
    return () => { clearTimeout(timer); controller.abort() }
  }, [base, customerOpen, customerSearch, locationId, pending, receipt, dashboard.canOperate])

  useEffect(() => {
    if (!dashboard.canOperate || !saleAvailable || busy || scanBusy || pending || returnMode ||
      receipt || showPayment || clearArmed || exitArmed || heldOperation) return
    function onKeyDown(event: KeyboardEvent) {
      if (event.defaultPrevented || event.repeat || event.isComposing ||
        event.ctrlKey || event.altKey || event.metaKey || event.shiftKey ||
        lock.current || scanLock.current) return
      if (customerOpen || productOpen || newCustomerOpen || document.querySelector('dialog[open]')) { if (['F2', 'F4', 'F9'].includes(event.key)) event.preventDefault(); return }
      if (event.key === 'F2') {
        event.preventDefault()
        if (historyPage) setHistoryPage(0)
        else {
          searchInput.current?.focus()
          searchInput.current?.select()
        }
      } else if (event.key === 'F4') {
        event.preventDefault()
        setCustomerSearch('')
        setCustomerResults([])
        setCustomerOpen(true)
      } else if (event.key === 'F9') {
        const button = checkoutButton.current
        if (!button || button.disabled) return
        event.preventDefault()
        // Reuse the normal checkout action, including its validation and focus return.
        button.focus()
        button.click()
      }
    }
    document.addEventListener('keydown', onKeyDown)
    return () => document.removeEventListener('keydown', onKeyDown)
  }, [dashboard.canOperate, saleAvailable, busy, scanBusy, pending, receipt,
    showPayment, clearArmed, exitArmed, historyPage, customerOpen, productOpen, newCustomerOpen, heldOperation, returnMode])

  useLayoutEffect(() => {
    if (!newCustomerOpen) return
    const dialog = customerDialog.current
    if (!dialog) return
    dialog.showModal()
    dialog.querySelector<HTMLInputElement>('input')?.focus()
    return () => dialog.close()
  }, [newCustomerOpen])

  function closeNewCustomer() {
    customerDialog.current?.close()
    setNewCustomerOpen(false)
    setNewCustomer({ name: '', phone: '', email: '' })
    setCustomerError('')
  }

  async function saveNewCustomer(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!canCreateCustomer || !saleAvailable || !newCustomerOpen || customerWrite.current ||
      customerNeedsReview || lock.current || scanLock.current || busy || pending || receipt ||
      newCustomer.name.trim().length < 2) return
    customerWrite.current = true
    setCustomerSaving(true)
    setCustomerError('')
    try {
      const created = await post<SaleCustomer>(`/businesses/${business.id}/customers`, {
        name: newCustomer.name.trim(), phone: newCustomer.phone.trim(), email: newCustomer.email.trim()
      })
      setCustomer(created)
      closeNewCustomer()
    } catch (cause) {
      if (cause instanceof UncertainWriteError) {
        setCustomerNeedsReview(true)
        setCustomerError('Creation status is unknown. Search existing customers before creating another record.')
      } else if (!(cause instanceof SessionExpiredError)) {
        setCustomerError(cause instanceof Error ? cause.message : 'Unable to save customer.')
      }
    } finally {
      customerWrite.current = false
      setCustomerSaving(false)
    }
  }

  function forgetResumedDraft() {
    if (resumedDraft) {
      try { sessionStorage.removeItem(heldKey) } catch { setHeldError('Unable to clear browser recovery data.') }
      setResumedDraft(false)
    }
  }

  async function executeHeld(operation: HeldOperation) {
    if (lock.current || scanLock.current || pending || receipt || !dashboard.canOperate ||
      !locations.some(x => x.id === operation.locationId)) return
    lock.current = true
    setBusy(true); setHeldError('')
    try {
      // Save the original key before sending a mutation. A reload can retry that same operation.
      const active = (resumedDraft || operation.kind === 'hold') ? { locationId, basket, customer, reviewProductIds,
        discountAmount: operation.kind === 'hold' ? operation.discountAmount ?? 0 : discountCents / 100 } : undefined
      sessionStorage.setItem(heldKey, JSON.stringify({ operation, active }))
      setHeldOperation(operation)
      const path = operation.kind === 'hold' ? heldBase : heldBase + '/' + operation.id + '/' + operation.kind
      const result = await post<HeldResult>(path, operation)
      const status = operation.kind === 'hold' ? 'Held' : operation.kind === 'resume' ? 'Resumed' : 'Cancelled'
      if (!Number.isSafeInteger(result.id) || result.id <= 0 || result.locationId !== operation.locationId ||
        result.status !== status || (operation.kind === 'hold' ? result.requestKey !== operation.requestKey :
          result.id !== operation.id || result.resolutionKey !== operation.requestKey))
        throw new Error('Held bill response could not be verified. Retry the same request.')
      if (operation.kind === 'resume') {
        if (!result.items?.length || !Array.isArray(result.products)) throw new Error('Resume response is incomplete.')
        const lines: Line[] = result.items.map(item => {
          const p = result.products!.find(x => x.id === item.productId)
          const unit = p?.conversions?.find(x => x.unitId === item.unitId)
          return { productId: item.productId, name: p?.name ?? 'Product #' + item.productId,
            quantity: item.quantity, expectedUnitPrice: item.expectedUnitPrice,
            editedUnitPrice: item.editedUnitPrice ?? undefined,
            expectedFactor: item.expectedFactor ?? undefined, unitId: item.unitId ?? undefined,
            expectedBaseUnitCode: item.expectedBaseUnitCode, expectedInventoryMode: item.expectedInventoryMode ?? 'StockManaged',
            unitCode: unit?.unitCode ?? p?.unitCode,
            baseUnitCode: p?.unitCode, basePrice: p?.salePrice, available: p?.available ?? 0, conversions: p?.conversions }
        })
        const changed = lines.filter(line => {
          const product = result.products!.find(p => p.id === line.productId)
          const unit = product?.conversions?.find(x => x.unitId === line.unitId)
          return !product || (line.unitId != null && (!unit || unit.factor !== line.expectedFactor)) ||
            (unit?.salePrice ?? product.salePrice) !== line.expectedUnitPrice ||
            (line.expectedBaseUnitCode != null && product.unitCode !== line.expectedBaseUnitCode) ||
            (line.expectedInventoryMode ?? 'StockManaged') !== (product.inventoryMode ?? 'StockManaged')
        })
        const selectedCustomer = result.customer ?? null
        sessionStorage.setItem(heldKey, JSON.stringify({ active: { locationId: result.locationId, basket: lines,
          customer: selectedCustomer, reviewProductIds: changed.map(line => line.productId), discountAmount: result.discountAmount } }))
        setResumedDraft(true); setBasket(lines); setLocation(result.locationId); setCustomer(selectedCustomer)
        setDiscountInput(result.discountAmount ? String(result.discountAmount) : '')
        setReviewProductIds(changed.map(line => line.productId))
        setHeldOpen(false)
        setError(changed.length ? 'A held item has changed. Remove and select it again before billing.' :
          result.customerId && !selectedCustomer ? 'Held customer is inactive. Select a customer before billing.' : '')
      } else {
        sessionStorage.removeItem(heldKey)
        setResumedDraft(false)
        setHeldOpen(false)
        if (operation.kind === 'hold') {
          setBasket([]); setCustomer(null); setReviewProductIds([]); setHeldOpen(false)
        }
      }
      setHeldOperation(null)
      setCash(''); setDueDate(''); setCreditConfirmed(false)
      setClearArmed(false); setExitArmed(false); setSearch('')
      setHint(operation.kind === 'hold' ? 'Bill held. Ready for a new sale.' : operation.kind === 'resume' ? 'Held bill resumed. Review the basket before checkout.' : 'Held bill cancelled.')
    } catch (cause) {
      // A definitive initial validation/access rejection is not an unknown outcome.
      // A retry after lost confirmation keeps the original operation key.
      if (!heldOperation && cause instanceof ApiResponseError && [400, 403, 404].includes(cause.status)) {
        try {
          if (operation.kind === 'hold' && basket.length) {
            sessionStorage.setItem(heldKey, JSON.stringify({ active: { locationId, basket, customer, reviewProductIds,
              discountAmount: operation.discountAmount ?? 0 } }))
            setResumedDraft(true)
          } else sessionStorage.removeItem(heldKey)
          setHeldOperation(null); setHeldOpen(false)
        } catch { /* Retain recovery state if local storage cannot be updated. */ }
      }
      setHeldError(cause instanceof Error ? cause.message : 'Unable to confirm held bill operation.')
    } finally { lock.current = false; setBusy(false) }
  }

  function holdBasket() {
    if (!basket.length || heldOperation || needsReview || pricingBlocked || !saleAvailable || !locationId ||
        !Number.isFinite(total) || total <= 0) return
    void executeHeld({ kind: 'hold', locationId, requestKey: operationKey(), customerId: customer?.id ?? null,
      pricingRevision: pricing?.pricingRevision, discountAmount: discountCents / 100,
      items: basket.map(({ productId, quantity, expectedUnitPrice, unitId, expectedFactor, expectedBaseUnitCode, expectedInventoryMode, editedUnitPrice }) =>
        ({ productId, quantity, expectedUnitPrice, unitId, expectedFactor, expectedBaseUnitCode, expectedInventoryMode, editedUnitPrice })) })
  }

  function addProduct(item: Product, fromScan = false) {
    if (!dashboard.canOperate || !saleAvailable || lock.current || busy || pending || receipt ||
      (scanLock.current && !fromScan)) return
    const existing = basket.find(line => line.productId === item.id && line.unitId == null)
    if (reviewProductIds.includes(item.id)) {
      setError('Remove the changed item before selecting it again.')
      return
    }
    const untracked = item.inventoryMode === 'Untracked'
    if (existing && (existing.expectedInventoryMode ?? 'StockManaged') !== (item.inventoryMode ?? 'StockManaged')) {
      setReviewProductIds(ids => [...new Set([...ids, item.id])])
      setError(t('inventory.modeChanged'))
      return
    }
    const remaining = untracked ? 1000000 - (existing?.quantity ?? 0) : Number((item.available - basketStock(basket, item.id)).toFixed(3))
    if (remaining < 0.001 - 0.0000001) {
      setError('Insufficient available stock for this product.')
      return
    }
    const nextQty = Number(((existing?.quantity ?? 0) +
      Math.min(1, remaining)).toFixed(3))
    if (!validQuantity(nextQty) || (!untracked && Math.round((nextQty + basketStock(basket, item.id, existing)) * 1000) > Math.round(item.available * 1000))) {
      setError('Insufficient available stock for this product.')
      return
    }
    if (!existing && basket.length >= 100) {
      setError('A receipt supports up to 100 products.')
      return
    }
    if (existing && (existing.expectedUnitPrice !== item.salePrice ||
      (existing.expectedBaseUnitCode != null && existing.expectedBaseUnitCode !== item.unitCode))) {
      setReviewProductIds(ids => [...new Set([...ids, item.id])])
      setError('Product or price changed. Remove the affected item and select it again.')
      return
    }
    const line = { productId: item.id, name: item.name, quantity: nextQty,
      editedUnitPrice: existing?.editedUnitPrice,
      expectedUnitPrice: item.salePrice, unitCode: item.unitCode, available: item.available,
      baseUnitCode: item.unitCode, expectedBaseUnitCode: item.unitCode,
      expectedInventoryMode: item.inventoryMode ?? 'StockManaged' as InventoryMode,
      basePrice: item.salePrice, conversions: item.conversions }
    setBasket(existing ? basket.map(previous => lineKey(previous) === lineKey(existing) ? line : previous) : [...basket, line])
    setCash('')
    setError('')
    setClearArmed(false)
    setExitArmed(false)
    setSearch('')
    searchInput.current?.focus()
  }

  async function submitBarcode(event: FormEvent) {
    event.preventDefault()
    const code = search.trim().toUpperCase()
    if (!code || scanLock.current || lock.current || busy || pending || receipt ||
      !dashboard.canOperate || !saleAvailable || !locationId) return
    scanLock.current = true
    setScanBusy(true)
    setError('')
    try {
      // The catalogue may contain stale or partial search results. Verify the exact code
      // at the current location, and never silently choose between two matching products.
      // The exact endpoint also resolves equivalent GTIN representations.
      // Preserve all returned matches so an alias/SKU collision cannot be hidden.
      const matching = await api<Product[]>(`${base}/products?locationId=${locationId}&search=${encodeURIComponent(code)}&exact=true`)
      if (matching.length === 1) addProduct(matching[0], true)
      else if (matching.length > 1) setError('This code matches multiple products. Select the correct product card.')
      else setError('No exact barcode or SKU match. Select a product card from the results.')
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : 'Unable to verify barcode.')
    } finally { scanLock.current = false; setScanBusy(false) }
  }

  // A filtered product search must not erase the stock limit for items in the basket.
  // The server still rechecks the real balance atomically when posting a sale.
  function availableStock(line: Line): number | undefined {
    if (line.expectedInventoryMode === 'Untracked') return undefined
    return products.find(x => x.id === line.productId)?.available ?? line.available
  }

  function fitsStock(line: Line, quantity = line.quantity, replacing = line) {
    const converted = stockQuantity(line, quantity)
    const current = products.find(x => x.id === line.productId)
    if (current && (current.inventoryMode ?? 'StockManaged') !== (line.expectedInventoryMode ?? 'StockManaged')) return false
    const knownStock = availableStock(line)
    return converted !== null && (knownStock === undefined || Math.round((converted + basketStock(basket, line.productId, replacing)) * 1000) <= Math.round(knownStock * 1000))
  }

  function changeUnit(line: Line, unitId: number) {
    if (scanLock.current || lock.current || busy || pending || receipt) return
    const selected = line.conversions?.find(x => x.unitId === unitId)
    if (unitId !== 0 && !selected) return
    if ((line.unitId ?? 0) === unitId) return
    if (basket.some(x => x.productId === line.productId && (x.unitId ?? 0) === unitId)) {
      setError('This unit is already in the basket. Adjust that line instead.')
      return
    }
    const next: Line = { ...line, quantity: 1, editedUnitPrice: undefined, unitId: selected?.unitId, expectedFactor: selected?.factor,
      unitCode: selected?.unitCode ?? line.baseUnitCode, expectedUnitPrice: selected?.salePrice ?? line.basePrice ?? line.expectedUnitPrice }
    if (!fitsStock(next, next.quantity, line)) {
      setError('Not enough base stock for one unit. Select another sale unit.')
      return
    }
    if (!Number.isFinite(moneyCents(next.expectedUnitPrice)) || next.expectedUnitPrice <= 0) {
      setError('Selected unit price is outside the supported billing range.')
      return
    }
    setBasket(previous => previous.map(x => lineKey(x) === lineKey(line) ? next : x))
    setCash(''); setError('')
  }

  function updateQuantity(line: Line, quantity: number) {
    if (scanLock.current || !validQuantity(quantity)) return
    if (!fitsStock(line, quantity)) {
      const knownStock = availableStock(line)
      setError(line.unitId == null && knownStock !== undefined
        ? `Only ${knownStock} ${line.unitCode ?? 'units'} available at this location.`
        : 'Quantity exceeds available base stock or cannot be converted exactly to three decimals.')
      return
    }
    setBasket(previous => previous.map(x => lineKey(x) === lineKey(line) ? { ...x, quantity } : x))
    setCash('')
    setError('')
  }

  function stepQuantity(line: Line, direction: -1 | 1) {
    const step = line.unitId != null || line.quantity >= 1 ? 1 : line.quantity >= 0.1 ? 0.1 :
      line.quantity >= 0.01 ? 0.01 : 0.001
    const knownStock = availableStock(line)
    const maximum = Math.min(1000000, line.unitId != null || knownStock === undefined ? 1000000 : Number((knownStock - basketStock(basket, line.productId, line)).toFixed(3)))
    const next = Number((direction > 0 ?
      Math.min(maximum, line.quantity + step) :
      Math.max(0.001, line.quantity - step)).toFixed(3))
    if (next !== line.quantity) updateQuantity(line, next)
  }

  async function startCashPayment(retry = false) {
    if (lock.current || scanLock.current || !dashboard.canOperate || (retry ? lookupState !== 'missing' : pricingBlocked)) return
    if (registerRequired) {
      if (dashboard.roleCode === 'Manager') {
        setError('Cash requires an open register. Ask the owner or an authorized cashier to record this sale.')
        return
      }
      lock.current = true; setBusy(true); setError('')
      try {
        const location = pending?.locationId ?? locationId
        const current = await api<CurrentRegister>(`/businesses/${business.id}/cash-register/current?locationId=${location}`)
        const session = current.session
        if (!session || !Number.isSafeInteger(session.id) || session.id <= 0 ||
          session.actorUserId !== userId || session.locationId !== location ||
          session.currencyCode !== business.currencyCode || session.closedAtUtc !== null) {
          setError(retry ? 'Open your cash register before retrying. Do not collect cash again.' :
            'Open your cash register before taking payment.')
          setRegisterRejected(true)
          setRegisterRefresh(x => x + 1)
          setHistoryPage(0)
          return
        }
      } catch {
        setError('Unable to verify the cash register. Check shift status before continuing.')
        return
      } finally { lock.current = false; setBusy(false) }
    }
    if (retry) void recordSale()
    else {
      // Default to exact tender for a new payment; retain an explicitly entered amount on reopening.
      setCash(previous => total === 0 ? '0.00' : previous === '' ? total.toFixed(2) : previous)
      setMixedPayment(false)
      setShowPayment(true)
    }
  }

  async function recordSale(openPrint = false, allocation?: ExplicitPayment) {
    const isCredit = pending ? !!pending.dueDate : allocation ? !!allocation.dueDate : method === 'Credit'
    const receivedCents = moneyCents(cash)
    if (lock.current || scanLock.current || !dashboard.canOperate || heldOperation || needsReview ||
      (!pending && (allocation ? !mixedAvailable || (isCredit && !creditAvailable) : isCredit ? !creditAvailable : !cashAvailable)) ||
      (pending && lookupState !== 'missing')) return
    if (!pending && (!locationId || !basket.length || pricingBlocked || basket.some(line =>
      !fitsStock(line) ||
      !Number.isFinite(line.expectedUnitPrice) || line.expectedUnitPrice < 0) ||
      hasZeroValueLine || !Number.isFinite(total) || total < 0 ||
      (allocation ? moneyCents(allocation.expectedTotal) !== totalCents || (isCredit && !customer) :
        isCredit ? !customer || !dueDate || !creditConfirmed : !Number.isFinite(receivedCents) || receivedCents < totalCents))) {
      setError(isCredit ? 'Select a customer and due date, then confirm the credit sale.' : 'Check basket quantities and enter enough cash before recording the sale.')
      return
    }
    const request: SaleRequest = pending ?? { locationId, lines: basket, tendered: allocation ? allocation.tendered : isCredit ? 0 : receivedCents / 100,
      pricingRevision: pricing?.pricingRevision, discountAmount: discountCents / 100,
      requestKey: operationKey(), customerId: customer?.id ?? null,
      ...(allocation ? { cashAmount: allocation.cashAmount, upiAmount: allocation.upiAmount,
        expectedTotal: allocation.expectedTotal, upiReceivedConfirmed: allocation.upiReceivedConfirmed,
        ...(allocation.dueDate ? { dueDate: allocation.dueDate } : {}) } : isCredit ? { dueDate } : {}) }
    // A request must survive a page reload before any financial POST is sent.
    // Do not fall back to memory-only recovery when browser storage is blocked.
    try {
      sessionStorage.setItem(key, JSON.stringify(request))
    } catch {
      setError('Sale not sent. Browser recovery storage is unavailable. Restore storage access before retrying; do not collect payment again.')
      return
    }
    lock.current = true
    setBusy(true)
    setLookupState('checking')
    setError('')
    setPrintNotice('')
    // Open during the cashier's click, before the async POST can lose user activation.
    let printTab: Window | null = null
    const closePrintTab = () => {
      try { printTab?.close() } catch { /* The sale outcome is independent of the PDF tab. */ }
      printTab = null
    }
    if (openPrint && !isCredit) {
      try {
        printTab = window.open('about:blank', '_blank')
        if (printTab) {
          printTab.opener = null
          printTab.document.title = 'Preparing receipt'
          printTab.document.body.textContent = 'Saving sale and preparing receipt…'
        }
      } catch { closePrintTab() }
    }
    let posted: Receipt
    try {
      setPending(request)
      posted = await post<Receipt>(isCredit ? creditBase : base, request)
      if (isCredit ? !matchesCreditReceipt(posted, request, business.id, business.currencyCode) : !matchesCashReceipt(posted, request, business.id, business.currencyCode))
        throw new UncertainWriteError('Sale confirmation could not be verified. Check the saved request; do not collect payment again.')
    } catch (cause) {
      closePrintTab()
      setError(cause instanceof Error ? cause.message : 'Unable to confirm sale.')
      if (cause instanceof ApiResponseError && cause.code === 'REGISTER_REQUIRED') {
        setRegisterRejected(true)
        setRegisterRefresh(x => x + 1)
        setShowPayment(false)
        setError('Open your cash register, then record the original request. Do not collect cash again.')
      }
      // Verified basket errors can be corrected after recovery; ambiguous outcomes
      // and access failures keep the original key available for receipt lookup.
      const editableRejection = cause instanceof ApiResponseError && (
        (cause.status === 400 &&
          ['CASH_SALE_BASKET_CHANGED', 'CASH_SALE_ZERO_VALUE_LINE', 'CASH_SALE_CUSTOMER_CHANGED', 'PRICE_EDIT_REJECTED', 'DISCOUNT_LIMIT'].includes(cause.code ?? '')) ||
        (cause.status === 409 && ['CASH_SALES_DISABLED', 'CREDIT_NOT_RELEASED', 'CREDIT_LIMIT_EXCEEDED', 'CREDIT_OVERDUE',
          'BILLING_SETTINGS_CHANGED', 'INVENTORY_COST_UNKNOWN', 'BELOW_COST', 'CASH_SALE_BASKET_CHANGED'].includes(cause.code ?? '')))
      const initialRejection = !pending && cause instanceof ApiResponseError &&
        [400, 403].includes(cause.status)
      if (request.cashAmount === undefined && (initialRejection || editableRejection)) {
        if (isCredit) setCreditConfirmed(false)
        try { sessionStorage.removeItem(key) } catch { /* Storage may be unavailable. */ }
        setPending(null)
        if (editableRejection) {
          if (['BILLING_SETTINGS_CHANGED', 'INVENTORY_COST_UNKNOWN', 'BELOW_COST', 'DISCOUNT_LIMIT', 'PRICE_EDIT_REJECTED'].includes(cause.code ?? '')) {
            setQuote(null)
            setPricingRefresh(value => value + 1)
          }
          if (cause.code === 'CASH_SALE_BASKET_CHANGED') {
            setReviewProductIds(ids => cause.productId == null ? ids : [...new Set([...ids, cause.productId])])
            setProducts([])
            setSearch('')
          }
          if (cause.code === 'CASH_SALE_CUSTOMER_CHANGED') {
            setCustomer(null); setCustomerOpen(true); setCustomerSearch('')
          }
          setShowPayment(false)
          setCash('')
        }
      }
      return
    } finally { lock.current = false; setBusy(false) }

    // The sale is committed. No print/window error may enter sale recovery.
    setReceipt(posted)
    if (!openPrint || isCredit) return
    if (!posted.printAvailable) {
      closePrintTab()
      setPrintNotice('Sale saved. RDLC printing is unavailable on this host.')
      return
    }
    try {
      if (!printTab || printTab.closed) throw new Error('Print tab unavailable')
      printTab.location.replace(`/api${base}/receipts/${posted.id}/pdf?locationId=${request.locationId}`)
    } catch {
      closePrintTab()
      setPrintNotice('Sale saved. Use Print receipt to open the PDF.')
    }
  }

  async function lookupReceipt(receiptId?: string) {
    if (lock.current || scanLock.current || !locationId || pending) return
    lock.current = true
    setBusy(true)
    setError('')
    const path = receiptId ? '/receipts/' + receiptId : '/latest'
    setPrintNotice('')
    try { setReceipt(await api<Receipt>(base + path + '?locationId=' + locationId)) }
    catch (cause) {
      setError(cause instanceof ApiResponseError && cause.status === 404
        ? 'No matching receipt at this location for your account.' : 'Unable to load the receipt.')
    } finally { lock.current = false; setBusy(false) }
  }

  if (receipt) return <CashReceipt receipt={receipt} businessName={business.name} timeZone={business.timeZoneId}
    pdfPath={receipt.paymentMethod === 'Credit' || receipt.creditDueDate
      ? `/api${creditBase}/business-invoices/${receipt.id}/pdf?locationId=${locationId}`
      : `/api${base}/receipts/${receipt.id}/pdf?locationId=${locationId}`} printNotice={printNotice}
    backLabel={pending ? 'New sale' : 'Back to checkout'} onBack={() => {
      if (pending) {
        try { sessionStorage.removeItem(key); sessionStorage.removeItem(heldKey) } catch { /* Storage may be unavailable. */ }
        setResumedDraft(false)
        setPending(null)
        setBasket([])
        setCustomer(null); setCustomerOpen(false); setCustomerSearch('')
        setCash(''); setDueDate(''); setCreditConfirmed(false)
      }
      setReceipt(null)
      setPrintNotice('')
      setSearch('')
      setShowPayment(false)
    }} />

  return <section className="pos-checkout" aria-label="Point of Sale checkout">
    {posHeader && createPortal(<div className="pos-header">
      <div className="pos-sale-context">
        <h2>{pending ? 'Recover Pending Sale' : returnMode ? t('posReturn.action') : t('posReturn.newSale')}</h2>
        {!pending && !heldOperation && <div className="pos-location-field">
          {locations.length === 1 ? <strong>{locations[0].name}</strong> : <>
            <label className="visually-hidden" htmlFor="pos-location">Store location</label>
            <MasterLookup id="pos-location" title="Select store location" value={locationId}
              emptyLabel="Select location" options={locations}
              disabled={busy || scanBusy || returnMode || basket.length > 0 || !locations.length}
              onChange={id => { setHistoryPage(0); setLocation(id); setCustomer(null); setCategoryId(null); setCataloguePage(1) }} />
          </>}
        </div>}
        {pending && <p>Check the previous transaction before recording it again.</p>}
      </div>
      <div className="pos-header-actions">
        {!returnMode && !pending && !heldOperation && <button type="button" className="btn btn-outline-secondary btn-sm pos-history-toggle" disabled={busy || scanBusy || !locationId}
            aria-expanded={historyPage > 0} aria-controls="pos-receipt-history"
            onClick={() => setHistoryPage(page => page ? 0 : 1)}>
            <ReceiptText size={16} /> {historyPage > 0 ? 'Back to products' : 'Receipt history'}
          </button>}
        {dashboard.roleCode === 'Owner' && !pending && !heldOperation && <button type="button"
          className="btn btn-outline-secondary btn-sm pos-history-toggle"
          disabled={busy || scanBusy || (returnMode ? returnBlocked : !dashboard.canOperate || !locationId || basket.length > 0 || resumedDraft || heldOpen || customerOpen || productOpen || newCustomerOpen || showPayment || exitArmed || clearArmed)}
          onClick={() => {
            if (returnMode) {
              try { sessionStorage.removeItem(returnKey) } catch { setError('Cannot clear return recovery storage.'); return }
              setReturnMode(false); setReturnBlocked(false)
            } else {
              if (returnInitial.error) { setError(returnInitial.error); return }
              setHistoryPage(0); setCategoryOpen(false); setError(''); setReturnMode(true)
            }
          }}><ReceiptText size={16} /> {returnMode ? t('posReturn.newSale') : t('posReturn.action')}</button>}
        <span className="pos-mode"><Check size={15} /> {returnMode ? t('posReturn.mode') : (pending?.dueDate || method === 'Credit' ? 'Credit' : 'Cash') + ' checkout'} · {business.currencyCode}</span>
        <button type="button" className="btn btn-outline-secondary btn-sm pos-exit-button"
          disabled={busy || scanBusy || !!pending || !!heldOperation || returnMode} onClick={() => basket.length ? setExitArmed(true) : onExit()}>
          <ArrowLeft size={15} /> Exit POS
        </button>
      </div>
    </div>, posHeader)}
    {exitArmed && <div className="pos-exit-confirm" role="alert">
      <span>Unposted basket items will be discarded when you leave checkout.</span>
      <button type="button" className="btn btn-outline-danger btn-sm" disabled={scanBusy} onClick={() => { forgetResumedDraft(); onExit() }}>Discard and exit</button>
      <button type="button" className="btn btn-outline-secondary btn-sm" onClick={() => setExitArmed(false)}>Stay in POS</button>
    </div>}
    {error && !showPayment && <div role="alert" className="alert alert-danger">{error}</div>}
    {!cashAvailable && <div className="alert alert-warning" role="status">
      Cash checkout is disabled in Business Settings. {creditAvailable ? 'Credit checkout is available in the owner pilot.' : 'Existing receipts can still be reviewed.'}
    </div>}
    {!pending && heldError && <p role="alert" className="alert alert-danger">{heldError}</p>}
    {!pending && heldOperation ? <section className="content-section" aria-label="Held bill recovery">
      <h2>Recover held bill</h2>
      <p>Retry the original draft operation. No payment or stock movement is involved.</p>
      <button type="button" className="btn btn-primary" disabled={busy} onClick={() => void executeHeld(heldOperation)}>Retry held bill operation</button>
    </section> : pending ? <section className="content-section pos-pending" aria-label="Pending sale recovery">
      <div className="pos-panel-heading"><h2>Pending {pending.dueDate ? 'credit' : 'cash'} sale</h2><span>Reference held for safe retry</span></div>
      <ul>{pending.lines.map(line => <li key={lineKey(line)}>{line.name} · {line.quantity}{line.unitCode ? ' ' + line.unitCode : ''} × {money(line.editedUnitPrice ?? line.expectedUnitPrice)}</li>)}</ul>
      <p>Customer: {pending.customerId ? `#${pending.customerId}` : 'Walk-in'}</p>
      <p><strong>Total {money(total)}</strong> · {pending.dueDate ? 'Credit due ' + pending.dueDate : 'Cash received ' + money(pending.tendered)}</p>
      {pending.cashAmount !== undefined && <p>Cash payment {money(pending.cashAmount)} · UPI payment {money(pending.upiAmount ?? 0)} · Do not collect payment again.</p>}
      <p role="status">{busy ? 'Recording sale…' : lookupState === 'missing' ? 'No posted receipt found for this sale.'
        : lookupState === 'unknown' ? 'Receipt status could not be verified. Do not create another sale.' : 'Checking for the posted receipt…'}</p>
      {(pending.cashAmount !== undefined ? pending.cashAmount > 0 : !pending.dueDate) && registerRequired && dashboard.roleCode !== 'Manager' &&
        <CashRegisterOpening key={locationId + ':' + registerRefresh} userId={userId} businessId={business.id} locationId={locationId}
          canOperate={dashboard.canOperate} disabled={busy || scanBusy} required />}
      {lookupState === 'missing' && <button type="button" className="btn btn-primary me-2"
        disabled={busy || scanBusy || !dashboard.canOperate}
        onClick={() => pending.cashAmount !== undefined || pending.dueDate ? void recordSale() : void startCashPayment(true)}>Record original request</button>}
      <button type="button" className="btn btn-outline-secondary" disabled={busy || scanBusy || lookupState === 'checking'}
        onClick={() => { setLookupState('checking'); setRefresh(n => n + 1) }}>Check status again</button>
    </section> : returnMode ? <PosReturnCart dashboard={dashboard} userId={userId} locationId={locationId}
      storageKey={returnKey} onBlocked={setReturnBlocked} /> : <div className="pos-grid">
      <section className="content-section pos-catalog" aria-label="Product selection">
        <h2 className="visually-hidden">Products</h2>
        {!historyPage && (dashboard.cashRegisterOpeningEnabled || registerRequired) &&
          dashboard.roleCode !== 'Manager' && locationId > 0 &&
          <CashRegisterOpening key={locationId + ':' + registerRefresh} userId={userId} businessId={business.id} locationId={locationId}
            canOperate={dashboard.canOperate} disabled={busy || scanBusy} required={registerRequired} compact />}
        {!historyPage && <div className="pos-product-toolbar">
          <form className="pos-search" role="search" onSubmit={event => void submitBarcode(event)}>
            <label className="visually-hidden" htmlFor="pos-product-search">Search product or scan barcode</label>
            <button type="button" className="btn btn-outline-secondary btn-sm" aria-label="Search items"
              aria-haspopup="dialog" aria-expanded={productOpen}
              disabled={busy || scanBusy || !dashboard.canOperate || !saleAvailable}
              onClick={() => setProductOpen(true)}><Search size={19} aria-hidden="true" /></button>
            <input ref={searchInput} id="pos-product-search" aria-keyshortcuts="F2" autoFocus className="form-control" type="search"
              placeholder="Search product, SKU or scan barcode…" maxLength={150} value={search}
              disabled={!dashboard.canOperate || busy} readOnly={scanBusy} onChange={event => setSearch(event.target.value)} />
            <button type="submit" className="btn btn-outline-primary btn-sm"
              disabled={!search.trim() || scanBusy || busy || !dashboard.canOperate || !saleAvailable} aria-label="Add exact barcode or SKU">
              {scanBusy ? 'Checking…' : 'Scan / Enter'}
            </button>
          </form>
          <div className="pos-catalogue-filters">
            <button type="button" className="btn btn-outline-secondary btn-sm" aria-expanded={categoryOpen} onClick={() => setCategoryOpen(value => !value)}>{t('pos.categories')}</button>
            {categoryOpen && (categoryError ? <span role="alert">{t('pos.categoryError')}</span> : categories === null ? <span role="status">{t('pos.loadingCategories')}</span> :
              <select className="form-select form-select-sm" aria-label={t('pos.categories')} value={categoryId ?? ''} onChange={event => {
                setCategoryId(event.target.value ? Number(event.target.value) : null); setCataloguePage(1)
              }}><option value="">{t('pos.allCategories')}</option>{categories.map(category => <option key={category.id} value={category.id}>{category.name}</option>)}</select>)}
            {categoryId !== null && <button type="button" className="btn btn-link btn-sm" onClick={() => { setCategoryId(null); setCataloguePage(1) }}>{t('pos.allCategories')}</button>}
              <div className="btn-group btn-group-sm" role="group" aria-label={t('pos.catalogueView')}>
                <button type="button" className={`btn btn-outline-secondary${catalogueView === 'grid' ? ' active' : ''}`} aria-pressed={catalogueView === 'grid'} onClick={() => setCatalogueView('grid')}>{t('pos.grid')}</button>
                <button type="button" className={`btn btn-outline-secondary${catalogueView === 'list' ? ' active' : ''}`} aria-pressed={catalogueView === 'list'} onClick={() => setCatalogueView('list')}>{t('pos.list')}</button>
              </div>
          </div>
        </div>}
        {productOpen && <LookupDialog title="Search items" searchId="pos-item-lookup-search"
          search={search} placeholder="Item code, name or barcode"
          columns={['Item code', 'Item name', 'Unit', 'Available stock', 'Sale price']}
          context={locations.find(location => location.id === locationId)?.name}
          rows={products.map(item => {
            const line = basket.find(entry => entry.productId === item.id && entry.unitId == null)
            const untracked = item.inventoryMode === 'Untracked'
            const remaining = untracked ? 1000000 - (line?.quantity ?? 0) : Number((item.available - basketStock(basket, item.id)).toFixed(3))
            return { id: item.id, cells: [item.sku, item.name, item.unitCode ?? '—',
              untracked ? t('inventory.withoutStock') : new Intl.NumberFormat(undefined, { maximumFractionDigits: 3 }).format(item.available), money(item.salePrice)],
              disabled: remaining < 0.001 || reviewProductIds.includes(item.id) || (!line && basket.length >= 100) }
          })}
          status={productsLoading ? 'Searching…' : hint}
          onSearch={value => { setProducts([]); setProductsLoading(true); setSearch(value) }}
          onSelect={id => {
            const item = products.find(entry => entry.id === id)
            setProductOpen(false)
            if (item) addProduct(item)
          }} onClose={() => setProductOpen(false)} />}
        {!historyPage && hint && <p className="pos-field-status" role="status">{hint}</p>}
        {!dashboard.canOperate && <p className="alert alert-warning" role="status">
          Your business is not enabled for checkout. Product selection is read-only.
        </p>}
        <div className="pos-catalog-results" aria-busy={!historyPage && productsLoading}>
          {historyPage > 0 ? <section id="pos-receipt-history" aria-label="Cash receipt history" className="pos-receipt-history">
            <div className="pos-receipt-heading">
              <h3>Receipt history</h3>
              <button type="button" className="btn btn-outline-secondary btn-sm" disabled={busy || scanBusy || !locationId}
                onClick={() => void lookupReceipt()}><ReceiptText size={16} /> Last Receipt</button>
            </div>
        <form className="pos-search" role="search" aria-label="Receipt lookup" onSubmit={event => {
          event.preventDefault()
          if (validReceiptNumber) void lookupReceipt(receiptNumber.trim())
        }}>
          <input className="form-control" aria-label="Receipt number" placeholder="Receipt number"
            inputMode="numeric" maxLength={19} value={receiptNumber} disabled={busy || scanBusy || !locationId}
            onChange={event => setReceiptNumber(event.target.value)} />
          <button type="submit" className="btn btn-outline-secondary btn-sm"
            disabled={busy || scanBusy || !locationId || !validReceiptNumber}>Find receipt</button>
        </form>
          {historyError ? <div role="alert">Unable to load receipt history.{' '}
            <button type="button" onClick={() => setHistoryRetry(value => value + 1)}>Retry history</button>
          </div> : !history ? <p role="status">Loading receipt history…</p> : <>
            {history.items.length === 0 ? <p>No receipts on this page.</p> :
              <ul className="list-group mb-2">{history.items.map(item => <li key={item.id} className="list-group-item">
                <button type="button" className="btn btn-link p-0" disabled={busy || scanBusy}
                  onClick={() => void lookupReceipt(String(item.id))}>Receipt #{item.id}</button>
                {' · '}{item.currencyCode} {item.total.toFixed(2)}{' · '}
                {new Date(item.postedAtUtc).toLocaleString(undefined, { timeZone: business.timeZoneId })}
              </li>)}</ul>}
            <div className="d-flex gap-2 align-items-center">
              <button type="button" className="btn btn-outline-secondary btn-sm" disabled={busy || scanBusy || historyPage === 1}
                onClick={() => setHistoryPage(page => page - 1)}>Previous</button>
              <span>Page {historyPage}</span>
              <button type="button" className="btn btn-outline-secondary btn-sm" disabled={busy || scanBusy || !history.hasMore}
                onClick={() => setHistoryPage(page => page + 1)}>Next</button>
            </div>
          </>}
          </section> : productsLoading ? <div className="pos-products-empty" role="status">
            <Package size={30} aria-hidden="true" /><strong>Loading products…</strong>
            <p>Checking available products and stock for this location.</p>
          </div> : products.length ? <div className={`pos-products-grid${catalogueView === 'list' ? ' pos-products-list' : ''}`}>
            {products.map(item => {
              const basketLine = basket.find(line => line.productId === item.id && line.unitId == null)
              const inBasket = basketStock(basket, item.id)
              const canAdd = dashboard.canOperate && saleAvailable && !busy && !scanBusy &&
                !reviewProductIds.includes(item.id) && (item.inventoryMode === 'Untracked'
                  ? (basketLine?.quantity ?? 0) < 1000000 : item.available - inBasket >= 0.001) &&
                (!!basketLine || basket.length < 100)
              return <button key={item.id} type="button" className="pos-product-card" disabled={!canAdd}
                aria-label={item.inventoryMode === 'Untracked' ? `Add ${item.name}, ${money(item.salePrice)}, ${t('inventory.withoutStock')}` : `Add ${item.name}, ${money(item.salePrice)}, ${item.available} ${item.unitCode ?? 'units'} available`}
                onClick={() => addProduct(item)}>
                <span className="pos-product-picture" aria-hidden="true">
                  <Package size={24} />
                  {item.imageUrl && <img className="pos-product-image" src={item.imageUrl} alt="" width={48} height={48}
                    loading="lazy" decoding="async" referrerPolicy="no-referrer" onError={event => { event.currentTarget.hidden = true }} />}
                </span>
                <span className="pos-product-meta">
                  {inBasket > 0 && <span className="pos-product-in-cart">{inBasket} {basket.some(line => line.productId === item.id && line.unitId != null) ? (item.unitCode ?? 'base units') + ' ' : ''}in cart</span>}
                  <strong>{item.name}</strong>
                  <small>{item.sku}</small>
                  <span className="pos-product-bottom"><b>{money(item.salePrice)}</b>
                    <span className={item.inventoryMode === 'Untracked' || item.available > 0 ? 'pos-stock-available' : 'pos-stock-empty'}>{item.inventoryMode === 'Untracked' ? t('inventory.withoutStock') : item.available > 0 ? `${item.available} ${item.unitCode ?? 'units'} in stock` : 'Out of stock'}</span></span>
                </span>
                <span className="pos-product-plus" aria-hidden="true"><Plus size={15} /></span>
              </button>
            })}
          </div> : <div className="pos-products-empty">
            <Package size={30} /><strong>No products to display</strong>
            <p>{hint || 'Only available products for the selected location can be sold.'}</p>
          </div>}
        </div>
        {!historyPage && <div className="pos-catalogue-paging">
            <span role="status">{productsLoading ? 'Loading...' : `${products.length} shown`}</span>
            <button type="button" className="btn btn-outline-secondary btn-sm" disabled={productsLoading || cataloguePage <= 1} onClick={() => setCataloguePage(page => page - 1)}>{t('pos.previousPage')}</button>
            <span>{t('pos.page')} {cataloguePage}</span>
            <button type="button" className="btn btn-outline-secondary btn-sm" disabled={productsLoading || products.length < 30 || cataloguePage >= 10000} onClick={() => setCataloguePage(page => page + 1)}>{t('pos.nextPage')}</button>
          </div>}
      </section>
      <section ref={basketPanel} className="content-section pos-basket" aria-label="Current sale basket">
        <div className="pos-panel-heading">
          <h2>Current Sale</h2>
          <span className="pos-count-pill">{basket.length} {basket.length === 1 ? 'product' : 'products'}</span>
        </div>
        <div className="pos-basket-toolbar">
          <button type="button" className="btn btn-outline-secondary btn-sm" disabled={busy || scanBusy || !dashboard.canOperate || !saleAvailable || !basket.length || needsReview || hasUnsupportedAmount || hasZeroValueLine || pricingBlocked || !Number.isFinite(total) || total <= 0}
            onClick={holdBasket}>Hold bill</button>
          <button type="button" className="btn btn-outline-secondary btn-sm" disabled={busy || scanBusy || !locationId || basket.length > 0}
            onClick={() => { setHeldError(''); setHeldOpen(true) }}>Held bills</button>
        {basket.length > 0 && <div className="pos-clear-action">
          {!clearArmed && <button type="button" className="pos-basket-clear"
            disabled={busy || scanBusy} onClick={() => setClearArmed(true)}><Trash2 size={15} /> Clear</button>}
          {clearArmed && <div className="pos-clear-confirm">
            <span>Clear this basket?</span>
            <button type="button" disabled={busy || scanBusy} onClick={() => {
              forgetResumedDraft(); setBasket([]); setCustomer(null); setCustomerOpen(false); setCustomerSearch(''); setReviewProductIds([]); setClearArmed(false); setCash('')
            }}>Yes, clear</button>
            <button type="button" onClick={() => setClearArmed(false)}>Cancel</button>
          </div>}
        </div>}
        </div>
        {basket.length > 0 && !pricingBlocked && total === 0 &&
          <p className="small mb-2" role="status">A held bill must have a positive total.</p>}
        {heldOpen && <dialog ref={heldDialog} className="entry-dialog" aria-label="Held bills"
          onCancel={event => { event.preventDefault(); if (!busy && !heldOperation) setHeldOpen(false) }}>
          <div className="d-flex justify-content-between align-items-center gap-2 mb-3">
            <h3 className="h5 mb-0">Held bills</h3>
            <button type="button" className="btn btn-outline-secondary btn-sm" disabled={busy || !!heldOperation} onClick={() => setHeldOpen(false)}>Close</button>
          </div>
          <p className="small">Drafts only — stock is not reserved. Review stock and price before payment.</p>
          {heldError && <p role="alert" className="text-danger">{heldError}</p>}
          {heldList === null ? <p role="status">Loading held bills…</p> : heldList.length === 0 ? <p>No held bills.</p> :
            <div className="table-responsive"><table className="table table-sm"><thead><tr><th>Draft</th><th>Total</th><th>Action</th></tr></thead>
              <tbody>{heldList.map(row => <tr key={row.id}><td>#{row.id}<small className="d-block">{row.createdAtUtc.slice(0, 10)}</small></td><td>{money(row.total)}</td>
                <td><div className="d-flex flex-wrap gap-1">
                  <button type="button" className="btn btn-outline-primary btn-sm" disabled={busy || !dashboard.canOperate || !saleAvailable}
                    onClick={() => void executeHeld({ kind: 'resume', id: row.id, locationId, requestKey: operationKey() })}>Resume #{row.id}</button>
                  <button type="button" className="btn btn-outline-secondary btn-sm" disabled={busy || !dashboard.canOperate}
                    onClick={() => { if (window.confirm('Cancel this held bill?')) void executeHeld({ kind: 'cancel', id: row.id, locationId, requestKey: operationKey() }) }}>Cancel #{row.id}</button>
                </div></td></tr>)}</tbody></table></div>}
        </dialog>}
        <div className="d-flex align-items-center justify-content-between gap-2 px-2 py-1">
          <span className="small text-truncate">Customer: <strong>{customer?.name ?? 'Walk-in'}</strong></span>
          <button type="button" className="btn btn-outline-secondary btn-sm" disabled={busy || scanBusy || !dashboard.canOperate || !saleAvailable}
            aria-haspopup="dialog" aria-expanded={customerOpen} aria-keyshortcuts="F4" onClick={() => { setCustomerOpen(v => !v); setCustomerSearch(''); setCustomerResults([]) }}>
            {customerOpen ? 'Close' : 'Select customer'}
          </button>
          {canCreateCustomer && <button type="button" className="btn btn-outline-secondary btn-sm"
            aria-label="New customer" title="New customer" aria-haspopup="dialog"
            disabled={busy || scanBusy || !saleAvailable || customerNeedsReview}
            onClick={() => setNewCustomerOpen(true)}><Plus size={16} aria-hidden="true" /></button>}
          {customer && <button type="button" className="btn btn-outline-secondary btn-sm" disabled={busy || scanBusy}
            onClick={() => { setCustomer(null); setCustomerOpen(false); setCustomerSearch('') }}>Walk-in</button>}
        </div>
        {customerOpen && <LookupDialog title="Search customers" searchId="pos-customer-search"
          search={customerSearch} placeholder="Customer name or phone" columns={['Customer', 'Phone']}
          rows={customerResults.map(item => ({ id: item.id, cells: [item.name, item.phone ?? '—'],
            label: item.name + (item.phone ? ' · ' + item.phone : '') }))}
          status={customerStatus}
          onSearch={value => { setCustomerSearch(value); setCustomerResults([]) }}
          onSelect={id => {
            const item = customerResults.find(x => x.id === id)
            if (item) { setCustomer(item); setCustomerOpen(false); setCustomerSearch(''); setCustomerNeedsReview(false) }
          }} onClose={() => { setCustomerOpen(false); setCustomerSearch('') }} />}
        {newCustomerOpen && <dialog ref={customerDialog} className="entry-dialog" aria-labelledby="pos-new-customer-heading"
          onCancel={event => { event.preventDefault(); if (!customerWrite.current) closeNewCustomer() }}
          onKeyDownCapture={event => {
            if (event.key === 'Escape') { event.preventDefault(); event.stopPropagation(); if (!customerWrite.current) closeNewCustomer() }
          }}>
          <h3 className="h5 mb-3" id="pos-new-customer-heading">New customer</h3>
          <form aria-busy={customerSaving} onSubmit={event => void saveNewCustomer(event)}>
            <fieldset disabled={customerSaving || customerNeedsReview}>
              <div className="mb-3">
                <label className="form-label" htmlFor="pos-new-customer-name">Customer name *</label>
                <input id="pos-new-customer-name" className="form-control" required minLength={2} maxLength={120}
                  value={newCustomer.name} onChange={event => setNewCustomer(value => ({ ...value, name: event.target.value }))} />
              </div>
              <div className="mb-3">
                <label className="form-label" htmlFor="pos-new-customer-phone">Phone</label>
                <input id="pos-new-customer-phone" className="form-control" type="tel" maxLength={25}
                  value={newCustomer.phone} onChange={event => setNewCustomer(value => ({ ...value, phone: event.target.value }))} />
              </div>
              <label className="form-label" htmlFor="pos-new-customer-email">Email</label>
              <input id="pos-new-customer-email" className="form-control" type="email" maxLength={160}
                value={newCustomer.email} onChange={event => setNewCustomer(value => ({ ...value, email: event.target.value }))} />
            </fieldset>
            {customerError && <p className="small text-danger mt-2" role="alert">{customerError}</p>}
            <div className="d-flex justify-content-end gap-2 mt-3">
              <button type="button" className="btn btn-outline-secondary" disabled={customerSaving} onClick={closeNewCustomer}>Cancel</button>
              <ActionButton busy={customerSaving} disabled={customerNeedsReview || newCustomer.name.trim().length < 2}>Save customer</ActionButton>
            </div>
          </form>
        </dialog>}
        {!basket.length && <div className="pos-basket-empty">
          <ShoppingBag size={34} /><strong>Your basket is empty</strong>
          <p>Select a product from the catalogue to start this sale.</p>
        </div>}
        {basket.length > 0 && <ul className="pos-basket-lines"><li className="pos-basket-columns" aria-hidden="true"><span>{t('pos.item')}</span><span>{t('pos.unit')}</span><span>{t('pos.qty')}</span><span>{t('pricing.sellingPrice')}</span><span>{t('pos.amount')}</span><span /></li>{basket.map((line, index) =>
          <li key={lineKey(line)} className="pos-basket-line">
            <div className="pos-line-description">
              <strong>{line.name}</strong>
              {line.expectedInventoryMode === 'Untracked' && <small>{t('inventory.withoutStock')}</small>}
              {reviewProductIds.includes(line.productId) && <span className="text-danger">
                Review required. Remove this item and select it again.
              </span>}
            </div>
            <div className="pos-line-unit" data-label={t('pos.unit')}>
              {!!line.conversions?.length ? <select className="form-select form-select-sm"
                aria-label={`Sale unit for ${line.name}`} disabled={busy || scanBusy || reviewProductIds.includes(line.productId)}
                value={line.unitId ?? 0} onChange={event => changeUnit(line, Number(event.target.value))}>
                <option value={0}>{line.baseUnitCode ?? 'Base unit'}</option>
                {line.conversions.map(unit => <option key={unit.unitId} value={unit.unitId}>
                  {unit.unitCode} · {unit.factor} {line.baseUnitCode}
                </option>)}
              </select> : <span>{line.unitCode ?? '—'}</span>}
              {line.unitId != null && line.expectedInventoryMode !== 'Untracked' && <small>{stockQuantity(line)} {line.baseUnitCode} stock</small>}
            </div>
            <div className="pos-quantity-control" aria-label={`Quantity of ${line.name}`}>
              <button type="button" aria-label={`Decrease quantity of ${line.name}`}
                disabled={busy || scanBusy || line.quantity === 1 || line.quantity <= 0.001 ||
                  (line.unitId != null && (line.quantity <= 1 || !fitsStock(line, Number((line.quantity - 1).toFixed(3)))))}
                onClick={() => stepQuantity(line, -1)}><Minus size={15} /></button>
              <input className="form-control form-control-sm" aria-label={`Quantity of ${line.name}`}
                type="number" min="0.001" max="1000000" step="0.001" disabled={busy || scanBusy} value={line.quantity}
                onFocus={event => event.currentTarget.select()}
                onClick={event => event.currentTarget.select()}
                onChange={event => updateQuantity(line, Number(event.target.value))} />
              <button type="button" aria-label={`Increase quantity of ${line.name}`}
                disabled={busy || scanBusy || (line.unitId != null
                  ? !fitsStock(line, Number((line.quantity + 1).toFixed(3)))
                  : !fitsStock(line, Number((line.quantity + 0.001).toFixed(3))))}
                onClick={() => stepQuantity(line, 1)}><Plus size={15} /></button>
            </div>
            <div className="pos-line-price" data-label={t('pricing.sellingPrice')}>
              {pricing?.allowProductPriceEditing ? <>
                <input className="form-control form-control-sm" type="number" min="0" step="0.01" inputMode="decimal"
                  aria-label={`${t('pricing.sellingPrice')} · ${line.name}`} disabled={busy || scanBusy}
                  value={line.editedUnitPrice ?? line.expectedUnitPrice}
                  onFocus={event => event.currentTarget.select()}
                  onClick={event => event.currentTarget.select()}
                  onChange={event => {
                    const value = event.target.value
                    setBasket(previous => previous.map(item => lineKey(item) === lineKey(line) ? {
                      ...item, editedUnitPrice: value === '' ? undefined : Number(value)
                    } : item))
                    setCash('')
                  }} />
              </> : <span>{money(line.editedUnitPrice ?? line.expectedUnitPrice)}</span>}
            </div>
            <b className="pos-line-amount" data-label={t('pos.amount')}>{money(lineAmounts[index] / 100)}</b>
            <button type="button" className="pos-remove-item" disabled={busy || scanBusy}
              aria-label={`Remove ${line.name}`} onClick={() => {
                setBasket(previous => previous.filter(x => lineKey(x) !== lineKey(line)))
                if (!basket.some(x => x.productId === line.productId && lineKey(x) !== lineKey(line)))
                  setReviewProductIds(ids => ids.filter(id => id !== line.productId))
                setCash('')
                setClearArmed(false)
              }}><Trash2 size={16} /></button>
          </li>)}</ul>}
        <div className="pos-basket-checkout">
          <div className="pos-subtotal-row"><span>{t('pos.totalProducts')}</span><strong>{basket.length}</strong></div>
          <div className="pos-subtotal-row"><span>{t('pricing.subtotal')}</span><strong>{money(subtotalCents / 100)}</strong></div>
          {basket.length > 0 && (pricingLoadError || currentQuote?.error || invalidEditedPrice || invalidDiscount) &&
            <p className="small text-danger pos-pricing-warning" role="alert">
              {pricingLoadError || currentQuote?.error || t(invalidDiscount ? 'pricing.discountInvalid' : 'pricing.review')}{' '}
              {(pricingLoadError || currentQuote?.error || invalidEditedPrice || !pricing?.enableDiscount) &&
                <button className="btn btn-link btn-sm p-0" type="button" onClick={() => {
                  setQuote(null)
                  setPricingRefresh(value => value + 1)
                  if (invalidEditedPrice) setBasket(lines => lines.map(line => ({ ...line, editedUnitPrice: undefined })))
                  if (pricing && !pricing.enableDiscount) setDiscountInput('')
                }}>{t('pricing.refresh')}</button>}
            </p>}
          {basket.length > 0 && pricing?.enableDiscount && <div className="pos-discount-row">
            <label className="form-label" htmlFor="pos-discount">{t('pricing.discount')}</label>
            <input className="form-control form-control-sm" id="pos-discount" type="number" min="0" step="0.01"
              max={currentQuote?.maximumDiscount} value={discountInput} disabled={busy || scanBusy}
              onFocus={event => event.currentTarget.select()}
              onClick={event => event.currentTarget.select()}
              onChange={event => { setDiscountInput(event.target.value); setCash(''); setCreditConfirmed(false) }} />
            <small className="text-body-secondary" aria-live="polite">{t('pricing.availableDiscount')} {currentQuote && !currentQuote.error ? money(currentQuote.maximumDiscount) : '…'}</small>
          </div>}
          {hasUnsupportedAmount && <p role="alert" className="pos-field-status">
            The basket amount cannot be represented accurately. Check prices and quantities or split the sale.
          </p>}
          {hasZeroValueLine && <p role="status" className="pos-field-status">
            A product line rounds to {money(0)}. Increase its quantity or remove it.
          </p>}
          <div className="pos-total-row"><span>{t('pos.totalPayable')}</span><strong>{money(total)}</strong></div>
          {creditAvailable && <div className="mb-2">
            <label htmlFor="pos-payment-method" className="form-label">Payment method</label>
            <select id="pos-payment-method" className="form-select form-select-sm" value={method}
              disabled={busy || scanBusy} onChange={event => {
                setMethod(event.target.value === 'Credit' ? 'Credit' : 'Cash')
                setCash(''); setCreditConfirmed(false); setError('')
              }}>
              {cashAvailable && <option value="Cash">Cash</option>}
              <option value="Credit">Credit</option>
            </select>
            {method === 'Credit' && <>
              <p className="small mt-1 mb-1">{customer ? 'Credit customer: ' + customer.name : 'Select a customer before recording credit.'}</p>
              <label htmlFor="pos-credit-due" className="form-label">Due date</label>
              <input id="pos-credit-due" className="form-control form-control-sm" type="date" value={dueDate}
                disabled={busy || scanBusy} onChange={event => { setDueDate(event.target.value); setCreditConfirmed(false) }} />
              <label className="form-check mt-2"><input className="form-check-input" type="checkbox" checked={creditConfirmed}
                disabled={busy || scanBusy} onChange={event => setCreditConfirmed(event.target.checked)} /> Confirm unpaid credit sale</label>
            </>}
          </div>}
          {mixedAvailable && <button type="button" className="btn btn-outline-primary w-100 mb-2"
            disabled={!dashboard.canOperate || busy || scanBusy || needsReview || hasZeroValueLine || pricingBlocked ||
              !basket.length || !Number.isFinite(total) || total <= 0 || basket.some(line => !fitsStock(line))}
            onClick={() => { setError(''); setCash(cashAvailable ? total.toFixed(2) : '0'); setMixedPayment(true); setShowPayment(true) }}>
            UPI / Mixed payment (development)
          </button>}
          <button ref={checkoutButton} type="button" aria-keyshortcuts="F9" className="btn btn-primary pos-record-button"
            disabled={!dashboard.canOperate || !saleAvailable || busy || scanBusy || needsReview || hasZeroValueLine || pricingBlocked ||
              !basket.length || !Number.isFinite(total) || total < 0 ||
              basket.some(line => !fitsStock(line)) ||
              (method === 'Credit' ? !creditAvailable || !customer || !dueDate || !creditConfirmed : !cashAvailable)}
            onClick={() => { setError(''); if (method === 'Credit') void recordSale(); else void startCashPayment() }}>
            <Banknote size={19} /> {method === 'Credit' ? 'Record credit sale' : 'Pay / Checkout'} <ArrowRight size={18} />
          </button>
        </div>
      </section>
    </div>}
    {!returnMode && !pending && !heldOperation && !showPayment && basket.length > 0 && <div className="pos-mobile-cart-bar">
      <span><strong>{money(total)}</strong><small>{t('pos.totalProducts')}: {basket.length}</small></span>
      <button type="button" className="btn btn-primary" onClick={() => { basketPanel.current?.scrollIntoView({ block: 'start' }); basketPanel.current?.querySelector<HTMLElement>('button:not([disabled])')?.focus({ preventScroll: true }) }}>{t('pos.viewCart')} <ArrowRight size={16}/></button>
    </div>}
    {!returnMode && showPayment && !pending && !receipt && <PosCashPaymentDialog amount={total}
      cash={cash} currency={business.currencyCode} lineCount={basket.length} busy={busy} error={error}
      onCashChange={value => { setCash(value); setError('') }} onCancel={() => setShowPayment(false)}
      autoOpen={dashboard.receiptAutoOpen === true}
      mixed={mixedPayment ? { cashAvailable, upiAvailable: !!pricing?.upiAvailable,
        partialAvailable: !!pricing?.partialPaymentsAvailable && creditAvailable, customerName: customer?.name } : undefined}
      onConfirm={(openPrint, allocation) => void recordSale(openPrint, allocation)} />}
  </section>
}
