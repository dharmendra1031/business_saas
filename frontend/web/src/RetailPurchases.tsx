import { Plus, Search } from 'lucide-react'
import { useEffect, useLayoutEffect, useRef, useState, type FormEvent } from 'react'
import { api, post, operationKey, ApiResponseError, SessionExpiredError, UncertainWriteError } from './api'
import { baseQuantity } from './stockQuantity'
import { moneyCents } from './posMoney'
import LookupDialog, { MasterLookup } from './LookupDialog'
import { ActionButton } from './ActionFeedback'
import GlobalProductPicker from './GlobalProductPicker'
import RetailProducts from './RetailProducts'
import PurchaseReturn from './PurchaseReturn'
import SupplierAccount from './SupplierAccount'

interface Supplier {
  id: number
  name: string
  phone?: string
  email?: string
  isActive: boolean
}

interface AlternateUnit { unitId: number; factor: number; unitCode?: string; isActive?: boolean }

interface Product {
  id: number
  name: string
  sku: string
  unitCode?: string
  conversions?: AlternateUnit[]
  salePrice?: number
  availableStock?: number | null
  inventoryMode?: string
  isActive: boolean
}

interface Page<T> {
  items: T[]
  total: number
  pageSize?: number
}

interface OrderRow {
  id: number
  locationId: number
  locationName: string
  supplierId: number
  supplierName: string
  status: string
  createdAtUtc: string
}

interface OrderLine {
  id: number
  productId: number
  name: string
  sku: string
  unitCode?: string
  baseUnitCode?: string
  conversionFactor?: number
  baseOrderedQuantity?: number
  baseReceivedQuantity?: number
  orderedQuantity: number
  unitCost: number
  salePrice?: number
  expectedSalePrice?: number | null
  proposedSalePrice?: number | null
  receivedQuantity: number
  remainingQuantity: number
}

interface Receipt {
  lines: { purchaseOrderLineId: number; quantity: number; previousSalePrice?: number | null;
    resultingSalePrice?: number | null; salePriceOutcome?: string | null }[]
  id: number
  status: string
  createdAtUtc: string
}

interface OrderDetail {
  id: number
  locationId: number
  supplierId: number
  status: string
  lines: OrderLine[]
  receivings: Receipt[]
}

interface PriceHistoryRow {
  productId: number; supplierId: number; supplierName: string; postedAtUtc: string
  quantity: number; unitCost: number; factor: number; unitCode: string; amount: number; baseRate: number
}
interface PriceHistory {
  products: { id: number; stock: number; salePrice: number }[]
  items: PriceHistoryRow[]; hasMore: boolean
}

interface NewLine {
  productId: number
  name: string
  sku: string
  unitCode?: string
  alternateUnits: AlternateUnit[]
  selectedUnitId: number
  quantity: string
  unitCost: string
  expectedSalePrice?: number
  sellingPrice: string
}

type PurchaseLineRequest = { productId: number; quantity: number; unitCost: number; expectedBaseUnitCode?: string; unitId?: number; expectedFactor?: number; expectedSalePrice?: number; proposedSalePrice?: number }
type DirectInvoice = { reference: string; paidAmount: number; paymentReference: string; confirmed: true }
type PendingPurchase =
  | { kind: 'order'; approveNow: boolean; request: { locationId: number; supplierId: number; lines: PurchaseLineRequest[]; requestKey: string; directInvoice?: DirectInvoice } }
  | { kind: 'receiving'; orderId: number; draftOnly: boolean; request: { lines: { purchaseOrderLineId: number; quantity: number }[]; requestKey: string } }

function validMasterPrice(value: string | number) {
  const cents = moneyCents(value)
  return Number.isSafeInteger(cents) && cents >= 0 && cents <= 999999999999
}

function readPendingPurchase(key: string): { operation: PendingPurchase | null; error: string } {
  const id = (value: number) => Number.isSafeInteger(value) && value > 0
  const quantity = (value: number) => baseQuantity(value, 1) !== null
  try {
    const raw = sessionStorage.getItem(key)
    if (!raw) return { operation: null, error: '' }
    const operation = JSON.parse(raw) as PendingPurchase
    if (!operation || !operation.request || !/^[a-f0-9]{32}$/.test(operation.request.requestKey) ||
      !Array.isArray(operation.request.lines) || !operation.request.lines.length || operation.request.lines.length > 50)
      throw new Error()
    if (operation.kind === 'order') {
      const direct = operation.request.directInvoice
      if (direct && (typeof direct.reference !== 'string' || !direct.reference.trim() || direct.confirmed !== true ||
        !Number.isFinite(moneyCents(direct.paidAmount)) || typeof direct.paymentReference !== 'string')) throw new Error()
      if (typeof operation.approveNow !== 'boolean' || !id(operation.request.locationId) || !id(operation.request.supplierId) ||
          operation.request.lines.some(line => !id(line.productId) || !quantity(line.quantity) ||
            !Number.isFinite(line.unitCost) || line.unitCost < 0 ||
            (line.expectedSalePrice === undefined) !== (line.proposedSalePrice === undefined) ||
            (line.expectedSalePrice !== undefined && (!validMasterPrice(line.expectedSalePrice) ||
              !validMasterPrice(line.proposedSalePrice!) || line.proposedSalePrice! <= 0 ||
              line.expectedSalePrice === line.proposedSalePrice)) ||
            (line.expectedBaseUnitCode !== undefined && (typeof line.expectedBaseUnitCode !== 'string' || !line.expectedBaseUnitCode.length || line.expectedBaseUnitCode.length > 12)) ||
            (line.unitId !== undefined && !id(line.unitId)) ||
            (line.unitId !== undefined) !== (line.expectedFactor !== undefined) ||
            baseQuantity(line.quantity, line.expectedFactor ?? 1) === null) ||
          new Set(operation.request.lines.map(line => `${line.productId}:${line.unitId ?? 0}`)).size !== operation.request.lines.length) throw new Error()
    } else if (operation.kind === 'receiving') {
      if (!id(operation.orderId) || typeof operation.draftOnly !== 'boolean' ||
          operation.request.lines.some(line => !id(line.purchaseOrderLineId) || !quantity(line.quantity)) ||
          new Set(operation.request.lines.map(line => line.purchaseOrderLineId)).size !== operation.request.lines.length) throw new Error()
    } else throw new Error()
    return { operation, error: '' }
  } catch {
    return { operation: null, error: 'Saved purchase recovery cannot be read. Reconcile purchase and receiving history before creating another record.' }
  }
}

function message(error: unknown): string {
  return error instanceof Error ? error.message : 'Unable to complete the request.'
}

export default function RetailPurchases({ businessId, canOperate, locations, roleCode, currencyCode, initialApprovalsOnly, globalCatalogueEnabled = false, userId }: {
  userId: number
  globalCatalogueEnabled?: boolean
  initialApprovalsOnly: boolean
  businessId: number
  canOperate: boolean
  locations: { id: number; name: string; code: string }[]
  roleCode: 'Owner' | 'Manager'
  currencyCode: string
}) {
  const [approvalsOnly, setApprovalsOnly] = useState(initialApprovalsOnly)
  const [orders, setOrders] = useState<OrderRow[]>([])
  const [total, setTotal] = useState(0)
  const [page, setPage] = useState(1)
  const [reload, setReload] = useState(0)
  const [loading, setLoading] = useState(true)
  const [loadError, setLoadError] = useState('')
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [busy, setBusy] = useState(false)
  const [creating, setCreating] = useState(false)
  const [directPurchase, setDirectPurchase] = useState(false)
  const [invoiceReference, setInvoiceReference] = useState('')
  const [paidAmount, setPaidAmount] = useState('0')
  const [paymentReference, setPaymentReference] = useState('')
  const [purchaseConfirmed, setPurchaseConfirmed] = useState(false)
  const [orderKey, setOrderKey] = useState(operationKey)
  const [receivingKey, setReceivingKey] = useState(operationKey)
  const [locationId, setLocationId] = useState(locations[0]?.id ?? 0)
  const [supplierSearch, setSupplierSearch] = useState('')
  const [supplierName, setSupplierName] = useState('')
  const [lookup, setLookup] = useState<'supplier' | 'product' | null>(null)
  const [catalogueOpen, setCatalogueOpen] = useState(false)
  const [privateProductOpen, setPrivateProductOpen] = useState(false)
  const privateProductDialog = useRef<HTMLDialogElement>(null)
  useLayoutEffect(() => {
    if (!privateProductOpen) return
    const element = privateProductDialog.current
    element?.showModal()
    return () => element?.close()
  }, [privateProductOpen])
  const [resolving, setResolving] = useState(false)
  const [lookupPage, setLookupPage] = useState(1)
  const [lookupTotal, setLookupTotal] = useState(0)
  const [lookupPageSize, setLookupPageSize] = useState(20)
  const [lookupError, setLookupError] = useState('')
  const [suppliers, setSuppliers] = useState<Supplier[]>([])
  const [lookupLoading, setLookupLoading] = useState(true)
  const [supplierId, setSupplierId] = useState(0)
  const [supplierFormOpen, setSupplierFormOpen] = useState(false)
  const [newSupplier, setNewSupplier] = useState({ name: '', phone: '', email: '' })
  const [addingSupplier, setAddingSupplier] = useState(false)
  const [supplierError, setSupplierError] = useState('')
  const supplierDialog = useRef<HTMLDialogElement>(null)
  const supplierSaving = useRef(false)

  useLayoutEffect(() => {
    if (!supplierFormOpen) return
    const dialog = supplierDialog.current
    if (!dialog) return
    dialog.showModal()
    dialog.querySelector<HTMLInputElement>('input')?.focus()
    return () => { dialog.close() }
  }, [supplierFormOpen])
  const [productSearch, setProductSearch] = useState('')
  const [products, setProducts] = useState<Product[]>([])
  const [lines, setLines] = useState<NewLine[]>([])
  useEffect(() => { setPurchaseConfirmed(false) }, [lines, supplierId, locationId])
  const focusQuantity = useRef<string | null>(null)

  useEffect(() => {
    if (focusQuantity.current === null) return
    document.getElementById('purchase-qty-' + focusQuantity.current)?.focus()
    focusQuantity.current = null
  }, [lines])
  const [selectedId, setSelectedId] = useState<number | null>(null)
  const receiveOnOpen = useRef(false)
  const [detail, setDetail] = useState<OrderDetail | null>(null)
  const [detailError, setDetailError] = useState('')
  const [draftEdit, setDraftEdit] = useState<Record<number, { quantity: string; unitCost: string }> | null>(null)
  const [cancelArmed, setCancelArmed] = useState(false)
  const [receiving, setReceiving] = useState<Record<number, string>>({})
  const [receivingOpen, setReceivingOpen] = useState(false)
  const [returnReceiptId, setReturnReceiptId] = useState<number | null>(null)
  const [accountReceiptId, setAccountReceiptId] = useState<number | null>(null)
  const basePath = `/businesses/${businessId}/purchase-orders`
  const historyPath = `/businesses/${businessId}/purchase-price-history`
  const historyIds = [...new Set(lines.map(x => x.productId))].sort((a, b) => a - b).join(',')
  const historyContext = `${historyPath}:${locationId}:${supplierId}:${historyIds}`
  const [history, setHistory] = useState<{ context: string; data: PriceHistory | null; failed: boolean } | null>(null)
  const [comparison, setComparison] = useState<{ productId: number; unitId: number } | null>(null)
  const [comparisonPage, setComparisonPage] = useState(1)
  const [comparisonData, setComparisonData] = useState<{ context: string; data: PriceHistory | null; failed: boolean } | null>(null)
  const comparisonContext = `${historyContext}:${comparison?.productId ?? 0}:${comparisonPage}`
  const activeComparison = comparison && lines.find(x => x.productId === comparison.productId && x.selectedUnitId === comparison.unitId)
  const shownHistory = history?.context === historyContext ? history : null
  const shownComparison = comparisonData?.context === comparisonContext ? comparisonData : null
  useEffect(() => {
    if (!creating || !historyIds || !supplierId || !locationId || supplierFormOpen || lookup !== null || catalogueOpen || privateProductOpen) return
    if (history?.context === historyContext && history.data) return
    const controller = new AbortController()
    const timer = setTimeout(() => {
      api<PriceHistory>(historyPath + '?' + new URLSearchParams({
        locationId: String(locationId), supplierId: String(supplierId), productIds: historyIds
      }), { signal: controller.signal }).then(data => {
        if (!controller.signal.aborted) setHistory({ context: historyContext, data, failed: false })
      }).catch(() => {
        if (!controller.signal.aborted) setHistory({ context: historyContext, data: null, failed: true })
      })
    }, 150)
    return () => { clearTimeout(timer); controller.abort() }
  }, [creating, historyIds, supplierId, locationId, historyPath, historyContext, supplierFormOpen, lookup, catalogueOpen, privateProductOpen])
  useEffect(() => {
    if (!creating || !comparison || !activeComparison || !supplierId || !locationId) return
    const controller = new AbortController()
    api<PriceHistory>(historyPath + '?' + new URLSearchParams({
      locationId: String(locationId), supplierId: String(supplierId), productIds: String(comparison.productId),
      compare: 'true', page: String(comparisonPage)
    }), { signal: controller.signal }).then(data => {
      if (!controller.signal.aborted) setComparisonData({ context: comparisonContext, data, failed: false })
    }).catch(() => {
      if (!controller.signal.aborted) setComparisonData({ context: comparisonContext, data: null, failed: true })
    })
    return () => controller.abort()
  }, [creating, comparison?.productId, comparison?.unitId, !!activeComparison, supplierId, locationId, historyPath, comparisonPage, comparisonContext])
  const recoveryKey = 'purchase-write:' + userId + ':' + basePath
  const [recovery] = useState(() => readPendingPurchase(recoveryKey))
  const [pendingWrite, setPendingWrite] = useState<PendingPurchase | null>(recovery.operation)
  const writeLock = useRef(false)
  const money = (amount: number) =>
    new Intl.NumberFormat('en-IN', { style: 'currency', currency: currencyCode }).format(amount)


  useEffect(() => {
    if (creating || selectedId !== null) return
    const controller = new AbortController()
    setLoading(true)
    setLoadError('')
    setOrders([])
    setTotal(0)
    api<Page<OrderRow>>(basePath + '?page=' + page + (approvalsOnly ? '&draftOnly=true' : ''), { signal: controller.signal })
      .then(data => {
        if (controller.signal.aborted) return
        setOrders(data.items)
        setTotal(data.total)
      })
      .catch(cause => {
        if (!controller.signal.aborted && !(cause instanceof SessionExpiredError)) setLoadError(message(cause))
      })
      .finally(() => { if (!controller.signal.aborted) setLoading(false) })
    return () => controller.abort()
  }, [basePath, page, reload, approvalsOnly, creating, selectedId])

  useEffect(() => {
    if (!creating || !lookup) return
    const controller = new AbortController()
    const supplier = lookup === 'supplier'
    const term = supplier ? supplierSearch : productSearch
    setLookupError('')
    setLookupTotal(0)
    setSuppliers([])
    setProducts([])
    setLookupLoading(true)
    const timer = setTimeout(async () => {
      try {
        const query = new URLSearchParams({ search: term.trim(), page: String(lookupPage) })
        if (supplier) {
          query.set('activeOnly', 'true')
          const data = await api<Page<Supplier>>(`/businesses/${businessId}/suppliers?${query}`, { signal: controller.signal })
          if (controller.signal.aborted) return
          setSuppliers(data.items)
          setLookupTotal(data.total)
          setLookupPageSize(data.pageSize ?? 20)
        } else {
          query.set('status', 'active')
          query.set('stockManagedOnly', 'true')
          query.set('locationId', String(locationId))
          const data = await api<Page<Product>>(`/businesses/${businessId}/products?${query}`, { signal: controller.signal })
          if (controller.signal.aborted) return
          setProducts(data.items.filter(item => item.isActive))
          setLookupTotal(data.total)
          setLookupPageSize(data.pageSize ?? 20)
        }
      } catch (cause) {
        if (!controller.signal.aborted && !(cause instanceof SessionExpiredError)) setLookupError(message(cause))
      } finally {
        if (!controller.signal.aborted) setLookupLoading(false)
      }
    }, 200)
    return () => { clearTimeout(timer); controller.abort() }
  }, [businessId, supplierSearch, productSearch, locationId, reload, creating, lookup, lookupPage])

  function openLookup(kind: 'supplier' | 'product') {
    setLookupPage(1)
    setLookupTotal(0)
    setLookupError('')
    if (kind === 'supplier') { setSupplierSearch(''); setSuppliers([]) }
    else setProducts([])
    setLookupLoading(true)
    setLookup(kind)
  }

  function changeLookupPage(next: number) {
    setSuppliers([])
    setProducts([])
    setLookupLoading(true)
    setLookupPage(next)
  }

  useEffect(() => {
    if (selectedId === null) return
    const controller = new AbortController()
    setDetail(null)
    setDraftEdit(null); setCancelArmed(false)
    setDetailError('')
    api<OrderDetail>(basePath + '/' + selectedId, { signal: controller.signal })
      .then(value => {
        if (controller.signal.aborted) return
        setDetail(value)
        setReceiving({})
        setReceivingOpen(receiveOnOpen.current && roleCode === 'Owner' && canOperate && value.status === 'Approved' && value.lines.some(line => line.remainingQuantity > 0))
        receiveOnOpen.current = false
      })
      .catch(cause => {
        if (!controller.signal.aborted && !(cause instanceof SessionExpiredError)) setDetailError(message(cause))
      })
    return () => controller.abort()
  }, [basePath, selectedId, reload, roleCode, canOperate])

  function closeSupplierForm() {
    supplierDialog.current?.close()
    setSupplierFormOpen(false)
    setNewSupplier({ name: '', phone: '', email: '' })
    setSupplierError('')
  }

  async function createSupplier(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!canOperate || busy || supplierSaving.current) return
    const name = newSupplier.name.trim()
    const phone = newSupplier.phone.trim()
    const email = newSupplier.email.trim()
    if (name.length < 2 || (!phone && !email)) {
      setSupplierError('Enter a supplier name and a phone number or email.')
      return
    }
    supplierSaving.current = true
    setAddingSupplier(true)
    setSupplierError('')
    try {
      const added = await post<Supplier>(`/businesses/${businessId}/suppliers`, { name, phone, email })
      setSuppliers([added])
      setSupplierId(added.id)
      setSupplierName(added.name)
      closeSupplierForm()
    } catch (cause) {
      if (!(cause instanceof SessionExpiredError)) setSupplierError(message(cause))
    } finally {
      supplierSaving.current = false
      setAddingSupplier(false)
    }
  }

  function resetOrderDraft() {
    setDirectPurchase(false); setInvoiceReference(''); setPaidAmount('0'); setPaymentReference(''); setPurchaseConfirmed(false)
    setLocationId(locations[0]?.id ?? 0)
    setSupplierId(0)
    setSupplierSearch('')
    setSupplierName('')
    setLookup(null)
    setSuppliers([])
    setLookupLoading(true)
    closeSupplierForm()
    setProductSearch('')
    setProducts([])
    setLines([]); setComparison(null); setHistory(null); setComparisonData(null)
  }

  function addLine(product: Product) {
    if (product.inventoryMode && product.inventoryMode !== 'StockManaged') {
      setError('Only stock-managed products can be purchased.')
      return
    }
    if (lines.some(x => x.productId === product.id && x.selectedUnitId === 0) || lines.length >= 50) return
    setLookup(null)
    focusQuantity.current = String(product.id)
    setLines(value => {
      const existing = value.find(line => line.productId === product.id)
      const expected = existing ? existing.expectedSalePrice :
        product.salePrice != null && validMasterPrice(product.salePrice) ? product.salePrice : undefined
      return [...value, {
        productId: product.id, name: product.name, sku: product.sku,
        unitCode: product.unitCode, alternateUnits: (product.conversions ?? []).filter(x => x.isActive && x.unitCode),
        selectedUnitId: 0, quantity: '1', unitCost: '', expectedSalePrice: expected,
        sellingPrice: existing ? existing.sellingPrice : expected != null && expected > 0 ? expected.toFixed(2) : ''
      }]
    })
    if (productSearch) { setProductSearch(''); setProducts([]); setLookupLoading(true) }
    setError('')
  }

  async function resolveItemCode() {
    const code = productSearch.trim()
    if (busy || resolving || lines.length >= 50) return
    if (!code) { openLookup('product'); return }
    setResolving(true)
    setError('')
    try {
      const result = await api<Page<Product>>(`/businesses/${businessId}/products?code=${encodeURIComponent(code)}&status=active&stockManagedOnly=true&page=1`)
      // Exact lookup includes both SKU and barcode. Never pick an ambiguous match.
      const match = result.total === 1 ? result.items[0] : undefined
      if (match?.isActive) {
        if (lines.some(line => line.productId === match.id && line.selectedUnitId === 0)) setError('This base unit is already in the order. Adjust its quantity or select another unit.')
        else addLine(match)
      } else {
        // Always offer local name search before catalogue adoption.
        openLookup('product')
      }
    } catch (cause) {
      if (!(cause instanceof SessionExpiredError)) setError(message(cause))
    } finally { setResolving(false) }
  }

  function selectedUnit(line: NewLine) {
    return line.alternateUnits.find(x => x.unitId === line.selectedUnitId)
  }

  const validOrderLines = lines.length > 0 && lines.every(line =>
    baseQuantity(Number(line.quantity), selectedUnit(line)?.factor ?? 1) !== null &&
    line.unitCost.trim() !== '' && Number.isFinite(Number(line.unitCost)) &&
    Number(line.unitCost) >= 0 && Number(line.unitCost) <= 99999999.99 &&
    Math.round(Number(line.unitCost) * 100) / 100 === Number(line.unitCost) &&
    (line.expectedSalePrice === undefined || (line.sellingPrice.trim() === '' ? line.expectedSalePrice === 0 :
      validMasterPrice(line.sellingPrice) && (Number(line.sellingPrice) > 0 || line.expectedSalePrice === 0))))
  function lineAmountCents(quantity: string | number, rate: string | number) {
    const cents = moneyCents(rate)
    const milli = Math.round(Number(quantity) * 1000)
    if (!Number.isFinite(cents) || !Number.isSafeInteger(milli) || milli < 0) return NaN
    const amount = (BigInt(cents) * BigInt(milli) + 500n) / 1000n
    return amount > BigInt(Number.MAX_SAFE_INTEGER) ? NaN : Number(amount)
  }
  const purchaseTotalCents = validOrderLines ? lines.reduce((sum, line) =>
    sum + lineAmountCents(line.quantity, line.unitCost), 0) : NaN
  const paidCents = moneyCents(paidAmount)
  const validDirect = Number.isSafeInteger(purchaseTotalCents) && purchaseTotalCents > 0 &&
    purchaseTotalCents <= 99999999999999 && invoiceReference.trim().length > 0 &&
    Number.isFinite(paidCents) && paidCents <= purchaseTotalCents &&
    (paidCents === 0 || paymentReference.trim().length > 0) && purchaseConfirmed
  const validReceiving = !!detail && detail.lines.some(line => Number(receiving[line.id] ?? '') > 0) &&
    detail.lines.every(line => {
      const quantity = Number(receiving[line.id] ?? '')
      return quantity === 0 || (quantity <= line.remainingQuantity &&
        baseQuantity(quantity, line.conversionFactor ?? 1) !== null)
    })

  function openOrder(id: number, receive = false) {
    receiveOnOpen.current = receive
    setSelectedId(id)
    setReceivingKey(operationKey())
    setReceiving({})
    setReceivingOpen(false)
    setError('')
    setNotice('')
  }

  const fullReceiving = validReceiving && !!detail && detail.lines.every(line =>
    Number(receiving[line.id] ?? '') === line.remainingQuantity)
  const statusLabel = (status: string) => roleCode === 'Owner'
    ? status === 'Draft' ? 'Pending approval' : status === 'Approved' ? 'Ready to receive' : status === 'Closed' ? 'Completed' : status
    : status

  function toggleReceiving() {
    if (!detail || busy) return
    setReceiving({})
    setReceivingOpen(value => !value)
    setError('')
  }

  async function createOrder(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!canOperate || busy || resolving || lookup || addingSupplier || supplierFormOpen || catalogueOpen || privateProductOpen) return
    const draft = (event.nativeEvent as SubmitEvent).submitter?.getAttribute('data-action') === 'draft'
    const direct = roleCode === 'Owner' && directPurchase && !draft
    if (direct && !validDirect) { setError('Verify the actual supplier invoice and payment.'); return }
    const approveNow = roleCode === 'Owner' && !draft && !direct
    if (!locationId || !supplierId || lines.length === 0 || lines.length > 50 ||
        !validOrderLines) {
      setError('Select location, supplier and 1–50 valid product lines.')
      return
    }

    await savePurchaseWrite({ kind: 'order', approveNow, request: {
      locationId, supplierId, lines: lines.map(x => {
        const unit = selectedUnit(x)
        return { productId: x.productId, quantity: Number(x.quantity), unitCost: Number(x.unitCost),
          expectedBaseUnitCode: x.unitCode, ...(unit ? { unitId: unit.unitId, expectedFactor: unit.factor } : {}),
          ...(x.expectedSalePrice !== undefined && x.sellingPrice.trim() !== '' &&
            Number(x.sellingPrice) !== x.expectedSalePrice
            ? { expectedSalePrice: x.expectedSalePrice, proposedSalePrice: Number(x.sellingPrice) } : {}) }
      }), requestKey: orderKey, ...(direct ? { directInvoice: { reference: invoiceReference.trim(),
        paidAmount: paidCents / 100, paymentReference: paidCents > 0 ? paymentReference.trim() : '', confirmed: true as const } } : {})
    } })
  }

  async function savePurchaseWrite(operation: PendingPurchase) {
    if (!canOperate || recovery.error || writeLock.current || busy) return
    const retry = pendingWrite !== null
    writeLock.current = true
    setBusy(true); setError(''); setNotice('')
    let savedId: number | null = null
    let stored = false
    let rejected = false
    try {
      sessionStorage.setItem(recoveryKey, JSON.stringify(operation))
      stored = true
      setPendingWrite(operation)
      const path = operation.kind === 'order' ? basePath : basePath + '/' + operation.orderId + '/receivings'
      const result = await post<{ id: number; status: string }>(path, operation.request)
      const statuses = operation.kind === 'order' ? ['Draft', 'Approved', 'Closed', 'Cancelled'] : ['Draft', 'Posted']
      if (!result || !Number.isSafeInteger(result.id) || result.id <= 0 || !statuses.includes(result.status))
        throw new UncertainWriteError('Purchase confirmation could not be verified. Retry the original request.')
      if (operation.kind === 'order' && operation.request.directInvoice && result.status !== 'Closed')
        throw new UncertainWriteError('Direct purchase confirmation could not be verified. Reconcile the order before continuing.')
      savedId = result.id
      if (operation.kind === 'order') {
        const approve = operation.approveNow && roleCode === 'Owner'
        if (approve && result.status === 'Draft') await post(basePath + '/' + savedId + '/approve', {})
        setNotice(result.status === 'Cancelled' ? 'This purchase order was cancelled. No stock was posted.' : operation.request.directInvoice ? 'Purchase invoice, stock and supplier account posted.' : approve
          ? 'Purchase order saved and approved. Stock changes only when goods are received.'
          : roleCode === 'Manager' ? 'Purchase order submitted for Owner approval.' : 'Purchase order saved as Draft.')
        if (approve || operation.request.directInvoice) setApprovalsOnly(false)
      } else {
        if (!operation.draftOnly && result.status === 'Draft')
          await post(basePath + '/' + operation.orderId + '/receivings/' + savedId + '/post', {})
        setNotice(operation.draftOnly && result.status === 'Draft'
          ? 'Receiving #' + savedId + ' saved as Draft. Stock has not changed.'
          : 'Receiving #' + savedId + ' posted. Stock and remaining PO quantity updated.')
      }
    } catch (cause) {
      // A definite initial rejection can be edited. An unresolved earlier request
      // remains recoverable even if a later retry is rejected.
      rejected = !retry && savedId === null && cause instanceof ApiResponseError && [400, 403, 404, 409].includes(cause.status)
      if (!(cause instanceof SessionExpiredError)) setError(savedId !== null
        ? operation.kind === 'order'
          ? 'Purchase order #' + savedId + ' was saved, but approval could not be confirmed. Check its status in the order details; approve there if still Draft. ' + message(cause)
          : 'Receiving #' + savedId + ' was saved, but stock posting could not be confirmed. Check Receiving history and use Post stock if still Draft. ' + message(cause)
        : !stored ? 'Unable to save recovery data. No purchase request was sent.' : message(cause))
    } finally {
      if (stored && (savedId !== null || rejected)) {
        try {
          sessionStorage.removeItem(recoveryKey)
          setPendingWrite(null)
          if (savedId !== null) {
            if (operation.kind === 'order') {
              setCreating(false); setOrderKey(operationKey()); resetOrderDraft()
              setPage(1); setSelectedId(savedId)
            } else {
              setSelectedId(operation.orderId)
              setReceivingKey(operationKey()); setReceiving({}); setReceivingOpen(false)
            }
            setReload(value => value + 1)
          }
        } catch { setError('Unable to clear saved purchase recovery. Retry only the original request.') }
      }
      writeLock.current = false; setBusy(false)
    }
  }

  const validDraftEdit = !!detail && !!draftEdit && detail.lines.every(line => {
    const entry = draftEdit[line.id]
    return !!entry && baseQuantity(Number(entry.quantity), line.conversionFactor ?? 1) !== null &&
      Number.isFinite(moneyCents(entry.unitCost)) && moneyCents(entry.unitCost) <= 9999999999
  })
  async function updateDraft(cancel = false) {
    if (!detail || detail.status !== 'Draft' || roleCode !== 'Owner' || !canOperate ||
        writeLock.current || busy || (cancel ? !cancelArmed : !validDraftEdit || !draftEdit)) return
    writeLock.current = true; setBusy(true); setError(''); setNotice('')
    try {
      const result = cancel
        ? await post<{ id: number; status: string }>(basePath + '/' + detail.id + '/cancel', {})
        : await api<{ id: number; status: string }>(basePath + '/' + detail.id + '/draft', {
            method: 'PUT', body: JSON.stringify({
              lines: detail.lines.map(line => ({ lineId: line.id, quantity: Number(draftEdit![line.id].quantity),
                unitCost: Number(draftEdit![line.id].unitCost), expectedQuantity: line.orderedQuantity, expectedUnitCost: line.unitCost }))
            })
          })
      if (result.id !== detail.id || result.status !== (cancel ? 'Cancelled' : 'Draft'))
        throw new UncertainWriteError('Draft confirmation could not be verified.')
      setNotice(cancel ? 'Purchase draft cancelled. Stock has not changed.' : 'Purchase draft updated. Stock has not changed.')
    } catch (cause) {
      if (!(cause instanceof SessionExpiredError)) setError(message(cause) + ' Check the order status before trying again.')
    } finally {
      setDraftEdit(null); setCancelArmed(false); setReload(x => x + 1)
      writeLock.current = false; setBusy(false)
    }
  }

  async function approve() {
    if (!detail || busy || roleCode !== 'Owner' || !canOperate) return
    setBusy(true)
    setError('')
    setNotice('')
    try {
      await post(basePath + '/' + detail.id + '/approve', {})
      setNotice('Order approved. Stock has not changed.')
      setReload(value => value + 1)
    } catch (cause) {
      if (!(cause instanceof SessionExpiredError)) setError(message(cause))
    } finally {
      setBusy(false)
    }
  }

  async function saveReceiving(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!detail || busy || !canOperate || !receivingOpen || detail.status !== 'Approved') return
    const draftOnly = (event.nativeEvent as SubmitEvent).submitter?.getAttribute('data-action') === 'draft'
    const receivingLines = detail.lines.filter(line => Number(receiving[line.id] ?? '0') > 0)
      .map(line => ({
        purchaseOrderLineId: line.id, quantity: Number(receiving[line.id])
      }))
    if (!validReceiving) {
      setError('Enter valid quantities within the remaining ordered amounts.')
      return
    }

    await savePurchaseWrite({ kind: 'receiving', orderId: detail.id, draftOnly,
      request: { lines: receivingLines, requestKey: receivingKey } })
  }

  async function postReceiving(receivingId: number) {
    if (!detail || busy || !canOperate) return
    setBusy(true)
    setError('')
    setNotice('')
    try {
      await post(`${basePath}/${detail.id}/receivings/${receivingId}/post`, {})
      setNotice(`Receiving #${receivingId} posted. Stock and remaining PO quantity updated.`)
      setReload(value => value + 1)
    } catch (cause) {
      if (!(cause instanceof SessionExpiredError)) {
        setError(message(cause))
        setReload(value => value + 1)
      }
    } finally {
      setBusy(false)
    }
  }

  if (pendingWrite || recovery.error) return <section className="content-section retail-masters business-module-card" aria-label="Pending purchase recovery">
    <h2>Purchase recovery</h2>
    {recovery.error && <p role="alert">{recovery.error}</p>}
    {pendingWrite && <>
      <p role="status">{busy ? 'Checking and saving the original request…' : 'Purchase save status is unresolved. Retry the original request; do not enter the goods again.'}</p>
      <p>{pendingWrite.kind === 'order' ? 'Purchase order' : 'Receiving for purchase #' + pendingWrite.orderId} · {pendingWrite.request.lines.length} product lines</p>
      {error && <p role="alert" className="text-danger">{error}</p>}
      <ActionButton type="button" busy={busy} disabled={!canOperate}
        onClick={() => void savePurchaseWrite(pendingWrite)}>Retry original purchase request</ActionButton>
      {!canOperate && <p>Purchase recovery requires active business access.</p>}
    </>}
  </section>

  return (
    <section className="content-section retail-masters business-module-card" aria-label="Purchase orders">
      <div className="masters-heading business-module-heading">
        <h2>Purchase Orders</h2>
        {canOperate && !creating && selectedId === null && <button type="button" className="btn btn-primary"
          onClick={() => { setOrderKey(operationKey()); setCreating(true); setError(''); setNotice('') }}>
          <Plus size={17} /> {roleCode === 'Owner' ? 'New Purchase' : 'New Purchase Order'}</button>}
      </div>
      {!canOperate && <div className="alert alert-warning" role="status">
        Subscription is inactive. Purchase records are read-only.
      </div>}
      {error && <div className="alert alert-danger" role="alert">{error}</div>}
      {loadError && <div className="alert alert-danger" role="alert">
        {loadError} <button className="btn btn-sm btn-outline-secondary ms-2" type="button"
          onClick={() => setReload(value => value + 1)}>Retry</button>
      </div>}
      {notice && <div className="alert alert-success" role="status">{notice}</div>}

      {creating && <form className="product-form" onSubmit={event => void createOrder(event)}>
        <h3>{roleCode === 'Owner' ? 'New purchase' : 'New purchase order'}</h3>
        <div className="form-grid">
          <div>
            <label className="form-label" htmlFor={locations.length !== 1 ? 'purchase-location' : undefined}>Location *</label>
            {locations.length === 1 ? <div className="fw-semibold">{locations[0].name}</div> :
              <MasterLookup id="purchase-location" title="Select purchase location" value={locationId}
                emptyLabel="Select location" options={locations} disabled={busy || resolving || addingSupplier}
                onChange={setLocationId} />}
          </div>
          <div>
            <label className="form-label" htmlFor="purchase-supplier">Supplier *</label>
            <div className="input-group">
              <input id="purchase-supplier" className="form-control" readOnly value={supplierName}
                placeholder="Select supplier" disabled={busy || addingSupplier || resolving}
                onClick={() => openLookup('supplier')}
                onKeyDown={event => { if (event.key === 'Enter') { event.preventDefault(); openLookup('supplier') } }} />
              <button type="button" className="btn btn-outline-secondary" aria-label="Search suppliers"
                disabled={busy || addingSupplier || resolving}
                onClick={() => openLookup('supplier')}><Search size={17}/></button>
              <button type="button" className="btn btn-outline-secondary" aria-label="+ New supplier" title="New supplier"
                aria-haspopup="dialog" disabled={busy || addingSupplier || resolving}
                onClick={() => setSupplierFormOpen(true)}><Plus size={17} aria-hidden="true" /></button>
            </div>
          </div>
        </div>
        <div className="mt-3">
          <h3>Order items</h3>
          <p className="field-help">Quantity and purchase rate use the selected purchase unit. Selling price is per base unit and shared across all purchase units. Changed prices apply at the first posted receiving, after owner approval; a newer master price is retained.</p>
          <div className="table-responsive">
            <table className="table table-sm align-middle business-record-table purchase-entry-table">
              <thead><tr><th>Item code</th><th>Item name</th><th>Unit</th><th>Qty</th>
                <th>Rate ({currencyCode})</th><th>Selling Price / Base Unit</th><th className="text-end">Amount</th><th></th></tr></thead>
              <tbody>{lines.map(line => {
                const purchaseUnit = selectedUnit(line)
                const rateUnit = purchaseUnit?.unitCode ?? line.unitCode ?? 'base unit'
                const convertedQuantity = line.selectedUnitId === 0 ? null :
                  baseQuantity(Number(line.quantity), purchaseUnit?.factor ?? 1)
                const enteredRate = Number(line.unitCost)
                const baseRate = purchaseUnit && purchaseUnit.factor > 0 && line.unitCost.trim() !== '' && Number.isFinite(enteredRate) && enteredRate >= 0
                  ? enteredRate / purchaseUnit.factor : null
                const previous = shownHistory?.data?.items.find(x => x.productId === line.productId)
                const productInfo = shownHistory?.data?.products.find(x => x.id === line.productId)
                const lastRate = previous ? previous.baseRate * (purchaseUnit?.factor ?? 1) : null
                const difference = lastRate !== null && line.unitCost.trim() !== '' && Number.isFinite(enteredRate)
                  ? enteredRate - lastRate : null
                return <tr key={`${line.productId}:${line.selectedUnitId}`}>
                <td>{line.sku}</td><td>{line.name}
                  {productInfo && <small className="d-block text-secondary">Stock: {productInfo.stock} {line.unitCode} · Selling: {productInfo.salePrice > 0 ? money(productInfo.salePrice) + ' / ' + (line.unitCode ?? 'base unit') : 'Not set'}</small>}
                  {supplierId > 0 && <button type="button" className="btn btn-link btn-sm p-0 text-start"
                    onClick={() => { setComparison({ productId: line.productId, unitId: line.selectedUnitId }); setComparisonPage(1) }}>Compare supplier rates</button>}
                </td>
                <td>{line.alternateUnits.length > 0 ? <select className="form-select form-select-sm mt-1"
                    aria-label={`Purchase unit for ${line.name}`} value={line.selectedUnitId} disabled={busy}
                    onChange={event => {
                      const id = Number(event.target.value)
                      if (lines.some(x => x.productId === line.productId && x.selectedUnitId === id)) return
                      setLines(values => values.map(x => x.productId === line.productId && x.selectedUnitId === line.selectedUnitId
                        ? { ...x, selectedUnitId: id, quantity: '1', unitCost: '' } : x))
                    }}>
                    <option value={0} disabled={line.selectedUnitId !== 0 && lines.some(x => x.productId === line.productId && x.selectedUnitId === 0)}>{line.unitCode ?? 'Base unit'}</option>
                    {line.alternateUnits.map(unit => <option key={unit.unitId} value={unit.unitId} disabled={line.selectedUnitId !== unit.unitId && lines.some(x => x.productId === line.productId && x.selectedUnitId === unit.unitId)}>
                      {unit.unitCode} = {unit.factor} {line.unitCode}
                    </option>)}
                  </select> : <span className="product-secondary">{line.unitCode}</span>}</td>
                <td><input id={`purchase-qty-${line.productId}${line.selectedUnitId === 0 ? "" : ":" + line.selectedUnitId}`} type="number" className="form-control" aria-label={`${line.name} quantity`}
                  disabled={busy} min="0.001" max="9999999.999" step="0.001" required value={line.quantity}
                  onChange={event => setLines(values => values.map(x =>
                    x.productId === line.productId && x.selectedUnitId === line.selectedUnitId ? { ...x, quantity: event.target.value } : x))}/>
                  {line.selectedUnitId !== 0 && <small className="d-block mt-1">
                    {convertedQuantity === null
                      ? 'Enter an exact base stock quantity.'
                      : `${convertedQuantity} ${line.unitCode} stock`}
                  </small>}</td>
                <td><small className="d-block text-nowrap">Rate / {rateUnit}</small>
                  <input type="number" className="form-control" aria-label={`${line.name} unit cost`}
                  min="0" max="99999999.99" step="0.01" required disabled={busy} value={line.unitCost}
                  onChange={event => setLines(values => values.map(x =>
                    x.productId === line.productId && x.selectedUnitId === line.selectedUnitId ? { ...x, unitCost: event.target.value } : x))}/>
                  {supplierId > 0 && <small className="d-block mt-1 text-secondary" aria-live="polite">
                    {lastRate !== null ? <>Last purchase: {money(lastRate)} / {rateUnit} · {previous!.postedAtUtc.slice(0, 10)}
                      <span className="d-block">{previous!.quantity} {previous!.unitCode} · {money(previous!.amount)}</span>
                      {difference !== null && <span className="d-block">Rate difference: {difference > 0 ? '+' : ''}{money(difference)}{lastRate > 0 ? ' (' + (difference / lastRate * 100).toFixed(2) + '%)' : ''}</span>}
                    </> : shownHistory?.failed ? 'Purchase history unavailable' : shownHistory?.data ? 'No purchase history' : 'Loading history…'}
                  </small>}
                  {baseRate !== null && line.unitCode && <small className="d-block mt-1 text-nowrap">
                    Approx. {new Intl.NumberFormat('en-IN', { maximumFractionDigits: 4, minimumFractionDigits: 2 }).format(baseRate)} {currencyCode} / {line.unitCode}
                  </small>}</td>
                <td>
                  <small className="d-block text-nowrap">Selling / {line.unitCode ?? 'base unit'}</small>
                  <input type="number" className="form-control" aria-label={line.name + ' selling price per ' + (line.unitCode ?? 'base unit')}
                    min="0" max="9999999999.99" step="0.01" placeholder={line.expectedSalePrice === 0 ? 'Not set' : 'Unavailable'}
                    disabled={busy || line.expectedSalePrice === undefined} value={line.sellingPrice}
                    onFocus={event => event.currentTarget.select()}
                    onChange={event => {
                      const sellingPrice = event.target.value
                      setLines(values => values.map(x => x.productId === line.productId ? { ...x, sellingPrice } : x))
                    }}/>
                  {line.expectedSalePrice !== undefined && line.sellingPrice.trim() !== '' &&
                    Number(line.sellingPrice) !== line.expectedSalePrice && <small className="d-block text-primary">
                      {money(line.expectedSalePrice)} → {validMasterPrice(line.sellingPrice) ? money(Number(line.sellingPrice)) : '—'}
                    </small>}
                  {line.sellingPrice.trim() !== '' && validMasterPrice(line.sellingPrice) && line.unitCost.trim() !== '' &&
                    Number.isFinite(enteredRate) && <small className="d-block text-secondary">
                      Est. margin / base unit: {money(Number(line.sellingPrice) - enteredRate / (purchaseUnit?.factor ?? 1))}
                    </small>}
                </td>
                <td className="text-end text-nowrap">{Number.isFinite(lineAmountCents(line.quantity, line.unitCost)) ? money(lineAmountCents(line.quantity, line.unitCost) / 100) : '—'}</td>
                <td><button className="btn btn-sm btn-outline-secondary" type="button" disabled={busy}
                  onClick={() => setLines(values => values.filter(x =>
                    (x.productId !== line.productId || x.selectedUnitId !== line.selectedUnitId)))}>Remove</button></td>
              </tr>
              })}
              {lines.length < 50 && <tr>
                <td colSpan={2}>
                  <label className="visually-hidden" htmlFor="purchase-product">Item code or name</label>
                  <div className="input-group">
                    <input id="purchase-product" className="form-control" value={productSearch} autoComplete="off"
                      placeholder={roleCode === 'Owner' ? 'Product code or barcode' : 'Item code'} disabled={busy || resolving} maxLength={100}
                      onChange={event => setProductSearch(event.target.value)}
                      onKeyDown={event => { if (event.key === 'Enter') { event.preventDefault(); void resolveItemCode() } }} />
                    <button type="button" className="btn btn-outline-secondary" aria-label="Search items"
                      disabled={busy || resolving} onClick={() => openLookup('product')}>
                      <Search size={17}/>
                    </button>
                  </div>
                </td>
                <td colSpan={6}></td>
              </tr>}
              </tbody>
            </table>
          </div>
          {globalCatalogueEnabled && canOperate && lines.length < 50 && <button type="button" className="btn btn-sm btn-outline-secondary" disabled={busy || resolving}
            onClick={() => setCatalogueOpen(true)}>Add from Global Catalogue</button>}
          {canOperate && lines.length < 50 && <button type="button" className="btn btn-sm btn-outline-secondary ms-2" disabled={busy || resolving}
            onClick={() => setPrivateProductOpen(true)}>New Private Product</button>}
          {lines.length >= 50 && <p className="field-help" role="status">Maximum 50 product/unit lines per purchase order.</p>}
          {lines.length > 0 && <p className="text-end mb-0">
            <strong>Total: {Number.isFinite(purchaseTotalCents) ? money(purchaseTotalCents / 100) : '—'}</strong>
          </p>}
        </div>
        {activeComparison && <div className="border rounded p-2 mb-3">
          <div className="d-flex justify-content-between align-items-center">
            <strong>Supplier price history — {activeComparison.name}</strong>
            <button type="button" className="btn btn-sm btn-outline-secondary" onClick={() => setComparison(null)}>Close comparison</button>
          </div>
          <p className="small">Latest posted purchase per supplier at this location. Historical rates are not current quotations.</p>
          {shownComparison?.failed ? <p role="status">Supplier price history unavailable. Close and reopen to retry.</p> : !shownComparison?.data ? <p role="status">Loading supplier rates…</p> : <>
            <div className="table-responsive"><table className="table table-sm">
              <thead><tr><th>Supplier / Date</th><th>Original purchase</th><th>Base rate</th><th>Selected unit rate</th></tr></thead>
              <tbody>{shownComparison.data.items.map(row => <tr key={row.supplierId}>
                <td>{row.supplierName}{row.supplierId === supplierId ? ' (selected)' : ''}<small className="d-block">{row.postedAtUtc.slice(0, 10)}</small></td>
                <td>{row.quantity} {row.unitCode} × {money(row.unitCost)}<small className="d-block">{money(row.amount)}</small></td>
                <td>{new Intl.NumberFormat('en-IN', { maximumFractionDigits: 6 }).format(row.baseRate)} {currencyCode} / {activeComparison.unitCode}</td>
                <td>{money(row.baseRate * (selectedUnit(activeComparison)?.factor ?? 1))} / {selectedUnit(activeComparison)?.unitCode ?? activeComparison.unitCode}</td>
              </tr>)}</tbody>
            </table></div>
            {!shownComparison.data.items.length && <p>No posted purchase history at this location.</p>}
            <div className="d-flex gap-2">
              <button type="button" className="btn btn-sm btn-outline-secondary" disabled={comparisonPage === 1} onClick={() => setComparisonPage(p => p - 1)}>Previous suppliers</button>
              <button type="button" className="btn btn-sm btn-outline-secondary" disabled={!shownComparison.data.hasMore} onClick={() => setComparisonPage(p => p + 1)}>Next suppliers</button>
            </div>
          </>}
        </div>}
        {roleCode === 'Owner' && <div className="mb-3">
          <label className="d-flex gap-2 align-items-center">
            <input type="checkbox" checked={directPurchase} disabled={busy} onChange={event => {
              setDirectPurchase(event.target.checked); setPurchaseConfirmed(false)
            }} /> Goods and invoice received — post direct purchase
          </label>
          {directPurchase && <div className="mt-2">
            <label className="form-label" htmlFor="direct-invoice-reference">Supplier invoice number</label>
            <input id="direct-invoice-reference" className="form-control mb-2" maxLength={120} disabled={busy}
              value={invoiceReference} onChange={event => { setInvoiceReference(event.target.value); setPurchaseConfirmed(false) }} />
            <label className="form-label" htmlFor="direct-paid">Amount already paid ({currencyCode})</label>
            <input id="direct-paid" className="form-control mb-2" type="number" min="0" step="0.01" disabled={busy}
              value={paidAmount} onChange={event => { setPaidAmount(event.target.value); setPurchaseConfirmed(false) }} />
            {paidCents > 0 && <>
              <label className="form-label" htmlFor="direct-payment-reference">Actual payment reference</label>
              <input id="direct-payment-reference" className="form-control mb-2" maxLength={120} disabled={busy}
                value={paymentReference} onChange={event => { setPaymentReference(event.target.value); setPurchaseConfirmed(false) }} />
            </>}
            {Number.isFinite(purchaseTotalCents) && Number.isFinite(paidCents) && paidCents <= purchaseTotalCents &&
              <p>Supplier outstanding: {money((purchaseTotalCents - paidCents) / 100)}</p>}
            <label className="d-flex gap-2 small"><input type="checkbox" checked={purchaseConfirmed} disabled={busy}
              onChange={event => setPurchaseConfirmed(event.target.checked)} /> Goods received and actual invoice/payment verified. No cash drawer or bank transfer will occur.</label>
          </div>}
        </div>}
        <div className="form-footer">
          <button type="button" className="btn btn-outline-secondary" disabled={busy || resolving || addingSupplier}
            onClick={() => { resetOrderDraft(); setCreating(false) }}>Cancel</button>
          <button type="submit" className="btn btn-primary"
            disabled={busy || resolving || addingSupplier || supplierFormOpen || !supplierId || !validOrderLines || (directPurchase && !validDirect)}>
            {busy ? 'Saving…' : roleCode === 'Owner' ? directPurchase ? 'Save Purchase & Update Stock' : 'Save Purchase' : 'Submit for Approval'}
          </button>
          {roleCode === 'Owner' && <button type="submit" data-action="draft"
            className="btn btn-outline-secondary" disabled={busy || resolving || addingSupplier || supplierFormOpen || !supplierId || !validOrderLines}>
            Save Draft
          </button>}
          {roleCode === 'Owner' && <small className="purchase-action-hint">{directPurchase ? 'Posts the received goods, supplier invoice and any confirmed external payment together.' : 'Save Purchase approves the order. Stock changes only when you receive goods.'}</small>}
        </div>
        {lookup === 'supplier' && <LookupDialog title="Search suppliers" searchId="purchase-supplier-search"
          search={supplierSearch} placeholder="Supplier name, phone or email" columns={['Supplier', 'Phone']}
          rows={suppliers.map(item => ({ id: item.id, cells: [item.name, item.phone || '—'], label: item.name }))}
          status={lookupLoading ? 'Searching…' : lookupError || (suppliers.length ? '' : 'No matching active suppliers')}
          pagination={{ page: lookupPage, hasMore: lookupPage * lookupPageSize < lookupTotal, busy: lookupLoading, onChange: changeLookupPage }}
          onSearch={value => { setSupplierSearch(value); setLookupPage(1); setSuppliers([]); setLookupLoading(true) }}
          onSelect={id => {
            const item = suppliers.find(x => x.id === id)
            if (item) { setSupplierId(item.id); setSupplierName(item.name); setLookup(null) }
          }} onClose={() => setLookup(null)} />}
        {lookup === 'product' && <LookupDialog title="Search items" searchId="purchase-item-search"
          search={productSearch} placeholder="Item code, name or barcode" columns={['Item code', 'Item name', 'Unit', 'Available stock']}
          context={locations.find(location => location.id === locationId)?.name}
          rows={products.filter(item => !lines.some(line => line.productId === item.id && line.selectedUnitId === 0))
            .map(item => ({ id: item.id, cells: [item.sku, item.name, item.unitCode ?? '—',
              item.availableStock == null ? '—' : new Intl.NumberFormat(undefined, { maximumFractionDigits: 3 }).format(item.availableStock)] }))}
          status={lookupLoading ? 'Searching…' : lookupError || (products.some(item => !lines.some(line => line.productId === item.id && line.selectedUnitId === 0)) ? '' : 'No selectable items on this page')}
          pagination={{ page: lookupPage, hasMore: lookupPage * lookupPageSize < lookupTotal, busy: lookupLoading, onChange: changeLookupPage }}
          onSearch={value => { setProductSearch(value); setLookupPage(1); setProducts([]); setLookupLoading(true) }}
          onSelect={id => { const item = products.find(x => x.id === id); if (item) addLine(item) }}
          onClose={() => setLookup(null)} />}
      </form>}

      {creating && catalogueOpen && canOperate && <GlobalProductPicker businessId={businessId} currencyCode={currencyCode} initialSearch={productSearch} requireStockManaged
        onClose={() => setCatalogueOpen(false)} onPrivateProduct={() => { setCatalogueOpen(false); setPrivateProductOpen(true) }}
        onSelect={product => { setCatalogueOpen(false); addLine(product) }} />}
      {creating && privateProductOpen && canOperate && <dialog ref={privateProductDialog} className="entry-dialog" aria-label="New private product"
        onCancel={event => event.preventDefault()}>
        <RetailProducts simpleEntry={roleCode === 'Owner'} businessId={businessId} currencyCode={currencyCode} canOperate={canOperate}
          onCancel={() => setPrivateProductOpen(false)} onCreated={product => { setPrivateProductOpen(false); addLine(product) }} />
      </dialog>}
      {creating && supplierFormOpen && <dialog ref={supplierDialog} className="entry-dialog" aria-labelledby="new-supplier-heading"
        onCancel={event => { event.preventDefault(); if (!supplierSaving.current) closeSupplierForm() }}
        onKeyDownCapture={event => {
          if (event.key === 'Escape') {
            event.preventDefault()
            event.stopPropagation()
            if (!supplierSaving.current) closeSupplierForm()
          }
        }}>
        <h3 id="new-supplier-heading" className="h5 mb-3">New supplier</h3>
        <form aria-busy={addingSupplier} onSubmit={event => void createSupplier(event)}>
          <fieldset disabled={addingSupplier}>
            <div className="mb-3">
              <label className="form-label" htmlFor="new-supplier-name">Supplier name *</label>
              <input className="form-control" id="new-supplier-name" required minLength={2} maxLength={120}
                value={newSupplier.name} onChange={event => setNewSupplier(value => ({ ...value, name: event.target.value }))} />
            </div>
            <div className="mb-3">
              <label className="form-label" htmlFor="new-supplier-phone">Phone</label>
              <input className="form-control" id="new-supplier-phone" type="tel" maxLength={25}
                value={newSupplier.phone} onChange={event => setNewSupplier(value => ({ ...value, phone: event.target.value }))} />
            </div>
            <div className="mb-2">
              <label className="form-label" htmlFor="new-supplier-email">Email</label>
              <input className="form-control" id="new-supplier-email" type="email" maxLength={160}
                value={newSupplier.email} onChange={event => setNewSupplier(value => ({ ...value, email: event.target.value }))} />
            </div>
          </fieldset>
          <p className="small mb-2">Enter a phone number or email.</p>
          {supplierError && <p className="text-danger small" role="alert">{supplierError}</p>}
          <div className="d-flex justify-content-end gap-2 mt-3">
            <button type="button" className="btn btn-outline-secondary" disabled={addingSupplier}
              aria-label="Cancel adding supplier" onClick={closeSupplierForm}>Cancel</button>
            <ActionButton busy={addingSupplier} busyLabel="Saving supplier…"
              disabled={newSupplier.name.trim().length < 2 || (!newSupplier.phone.trim() && !newSupplier.email.trim())}>Save supplier</ActionButton>
          </div>
        </form>
      </dialog>}

      {!creating && selectedId === null && <div className="product-form">
        <h3>Purchase order list</h3>
        {roleCode === 'Owner' && <label><input type="checkbox" checked={approvalsOnly}
          onChange={e => { setApprovalsOnly(e.target.checked); setPage(1) }} /> Awaiting approval only</label>}
        {loading ? <p role="status">Loading purchase orders…</p>
          : loadError ? null
            : !orders.length ? <p className="masters-empty">No purchase orders yet.</p>
              : <div className="table-responsive">
                <table className="table table-sm align-middle business-record-table">
                  <thead><tr><th>Order</th><th>Supplier</th><th>Location</th><th>Status</th><th></th></tr></thead>
                  <tbody>{orders.map(order => <tr key={order.id}>
                    <td>#{order.id}</td><td>{order.supplierName}</td>
                    <td>{order.locationName}</td><td>{statusLabel(order.status)}</td>
                    <td><div className="purchase-row-actions">
                      {roleCode === 'Owner' && canOperate && order.status === 'Approved' &&
                        <button type="button" className="btn btn-sm btn-primary"
                          aria-label={'Receive goods for purchase #' + order.id} onClick={() => openOrder(order.id, true)}>Receive goods</button>}
                      <button type="button" className="btn btn-sm btn-outline-secondary" onClick={() => openOrder(order.id)}>Details</button>
                    </div></td>
                  </tr>)}</tbody>
                </table>
              </div>}
        {!loading && !loadError && (page > 1 || total > 20) && <div className="masters-pages">
          <span className="small text-secondary">Page {page} · {total} orders</span>
          <div className="btn-group">
            <button type="button" className="btn btn-sm btn-outline-secondary"
              disabled={page === 1} onClick={() => setPage(x => x - 1)}>Previous</button>
            <button type="button" className="btn btn-sm btn-outline-secondary"
              disabled={page * 20 >= total} onClick={() => setPage(x => x + 1)}>Next</button>
          </div>
        </div>}
      </div>}

      {!creating && selectedId !== null && <div className="product-form">
        <div className="masters-heading">
          <h3>{receivingOpen ? 'Goods receiving' : 'Purchase order'} #{selectedId}</h3>
          <button type="button" className="btn btn-sm btn-outline-secondary"
            disabled={busy} onClick={() => {
              if (receivingOpen) toggleReceiving()
              else { setSelectedId(null); setDetail(null) }
            }}>{receivingOpen ? 'Back to purchase order' : 'Back to orders'}</button>
        </div>
        {detailError && <div className="alert alert-danger">{detailError}</div>}
        {!detail && !detailError && <p role="status">Loading order…</p>}
        {detail && !receivingOpen && <>
          <p>Status: <strong>{detail.status === 'Draft' && roleCode === 'Manager' ? 'Awaiting owner approval' : statusLabel(detail.status)}</strong></p>
          {canOperate && roleCode === 'Owner' && detail.status === 'Draft' && <div className="d-flex gap-2 flex-wrap mb-3">
            {!draftEdit && !cancelArmed && <>
              <button type="button" className="btn btn-primary" disabled={busy} onClick={() => void approve()}>Approve purchase order</button>
              <button type="button" className="btn btn-outline-secondary" disabled={busy} onClick={() => setDraftEdit(
                Object.fromEntries(detail.lines.map(line => [line.id, { quantity: String(line.orderedQuantity), unitCost: String(line.unitCost) }]))
              )}>Edit draft quantities and rates</button>
              <button type="button" className="btn btn-outline-danger" disabled={busy} onClick={() => setCancelArmed(true)}>Cancel purchase draft</button>
            </>}
            {draftEdit && <>
              <button type="button" className="btn btn-primary" disabled={busy || !validDraftEdit} onClick={() => void updateDraft()}>Save draft changes</button>
              <button type="button" className="btn btn-outline-secondary" disabled={busy} onClick={() => setDraftEdit(null)}>Discard changes</button>
            </>}
            {cancelArmed && <>
              <span role="status">Cancel this draft? Its history will be retained.</span>
              <button type="button" className="btn btn-danger" disabled={busy} onClick={() => void updateDraft(true)}>Confirm cancellation</button>
              <button type="button" className="btn btn-outline-secondary" disabled={busy} onClick={() => setCancelArmed(false)}>Keep draft</button>
            </>}
          </div>}
          <div className="table-responsive">
            <table className="table table-sm align-middle business-record-table">
              <thead><tr><th>Product</th><th className="text-end">Ordered</th>
                <th className="text-end">Received</th><th className="text-end">Remaining</th>
                <th className="text-end">Unit cost</th><th>Selling Price / Base Unit</th></tr></thead>
              <tbody>{detail.lines.map(line => <tr key={line.id}>
                <td>{line.name}<span className="product-secondary">{line.sku}{line.unitCode ? ` · ${line.unitCode}` : ''}</span></td>
                <td className="text-end">{draftEdit ? <input className="form-control form-control-sm" type="number" min="0.001" step="0.001" disabled={busy}
                  aria-label={`Draft quantity for ${line.name} ${line.unitCode ?? ""}`} value={draftEdit[line.id]?.quantity ?? ""}
                  onChange={event => setDraftEdit(value => value && ({ ...value, [line.id]: { ...value[line.id], quantity: event.target.value } }))} /> : line.orderedQuantity.toFixed(3)}
                  {line.conversionFactor != null && line.conversionFactor !== 1 &&
                    <small className="d-block">{draftEdit ? baseQuantity(Number(draftEdit[line.id]?.quantity), line.conversionFactor) ?? "—" : line.baseOrderedQuantity} {line.baseUnitCode}</small>}</td>
                <td className="text-end">{line.receivedQuantity.toFixed(3)}
                  {line.conversionFactor != null && line.conversionFactor !== 1 &&
                    <small className="d-block">{line.baseReceivedQuantity} {line.baseUnitCode}</small>}</td>
                <td className="text-end"><strong>{draftEdit ? draftEdit[line.id]?.quantity : line.remainingQuantity.toFixed(3)}</strong></td>
                <td className="text-end">{draftEdit ? <input className="form-control form-control-sm" type="number" min="0" step="0.01" disabled={busy}
                  aria-label={`Draft rate for ${line.name} ${line.unitCode ?? ""}`} value={draftEdit[line.id]?.unitCost ?? ""}
                  onChange={event => setDraftEdit(value => value && ({ ...value, [line.id]: { ...value[line.id], unitCost: event.target.value } }))} /> : `${line.unitCost.toFixed(2)} ${currencyCode}`}</td>
                <td>{line.proposedSalePrice != null ? <>
                  <strong>{money(line.expectedSalePrice ?? 0)} → {money(line.proposedSalePrice)}</strong>
                  <small className="d-block">Current master: {line.salePrice != null ? money(line.salePrice) : '—'}</small>
                </> : line.salePrice != null ? money(line.salePrice) : '—'}</td>
              </tr>)}</tbody>
            </table>
          </div>
          <p className="text-end">
            <strong>Ordered value: {money(detail.lines.reduce((sum, line) =>
              sum + (draftEdit ? lineAmountCents(draftEdit[line.id]?.quantity ?? '', draftEdit[line.id]?.unitCost ?? '') : lineAmountCents(line.orderedQuantity, line.unitCost)), 0) / 100)}</strong>
            <span className="product-secondary">
              Received value: {money(detail.lines.reduce((sum, line) =>
                sum + lineAmountCents(line.receivedQuantity, line.unitCost), 0) / 100)}
            </span>
          </p>
          {canOperate && detail.status === 'Approved' &&
            <button type="button" className="btn btn-primary" disabled={busy}
              onClick={toggleReceiving}>Receive goods</button>}
          <div className="mt-3">
            <h3>Receiving history</h3>
            {!detail.receivings.length ? <p className="masters-empty">No receiving vouchers yet.</p>
              : <div className="table-responsive">
                <table className="table table-sm align-middle business-record-table">
                  <thead><tr><th>Receiving</th><th>Items received</th><th>Status</th><th></th></tr></thead>
                  <tbody>{detail.receivings.map(receipt => {
                    const validLines = receipt.lines.length > 0 && receipt.lines.every(item => {
                      const ordered = detail.lines.find(x => x.id === item.purchaseOrderLineId)
                      return !!ordered && Number.isFinite(item.quantity) && item.quantity > 0 &&
                        item.quantity <= ordered.remainingQuantity &&
                        baseQuantity(item.quantity, ordered.conversionFactor ?? 1) !== null
                    })
                    return <tr key={receipt.id}>
                      <td>#{receipt.id}</td>
                      <td>{receipt.lines.map(item => {
                        const ordered = detail.lines.find(x => x.id === item.purchaseOrderLineId)
                        return <div key={item.purchaseOrderLineId}>
                          {ordered?.name ?? 'Unknown PO item'} · {item.quantity.toFixed(3)}{ordered?.unitCode ? ` ${ordered.unitCode}` : ''}
                          {item.salePriceOutcome && <small className={'d-block ' + (item.salePriceOutcome === 'SkippedPriceChanged' ? 'text-warning' : 'text-success')}>
                            {item.salePriceOutcome === 'Applied' ? 'Selling price updated' : item.salePriceOutcome === 'AlreadyCurrent' ? 'Selling price already current' : 'Newer master price retained — proposal skipped'}:
                            {' '}{money(item.previousSalePrice ?? 0)} → {money(item.resultingSalePrice ?? 0)}
                          </small>}
                        </div>
                      })}</td>
                      <td>{receipt.status}</td>
                      <td>{canOperate && receipt.status === 'Draft' &&
                        <button type="button" className="btn btn-sm btn-outline-primary"
                          disabled={busy || !validLines}
                          onClick={() => void postReceiving(receipt.id)}>Post stock</button>}
                        {roleCode === 'Owner' && receipt.status === 'Posted' && <button type="button" className="btn btn-sm btn-outline-secondary"
                          disabled={busy} onClick={() => setReturnReceiptId(receipt.id)}>Returns</button>}
                        {roleCode === 'Owner' && receipt.status === 'Posted' && <button type="button" className="btn btn-sm btn-outline-secondary ms-1"
                          disabled={busy} onClick={() => setAccountReceiptId(receipt.id)}>Supplier account</button>}</td>
                    </tr>
                  })}</tbody>
                </table>
              </div>}
          </div>
        </>}
        {detail && accountReceiptId !== null && <SupplierAccount key={detail.id + ':' + accountReceiptId}
          path={basePath + '/' + detail.id + '/receivings/' + accountReceiptId + '/supplier-account'}
          receiptId={accountReceiptId} userId={userId} onClose={() => setAccountReceiptId(null)} />}
        {detail && returnReceiptId !== null && <PurchaseReturn key={detail.id + ':' + returnReceiptId}
          path={basePath + '/' + detail.id + '/receivings/' + returnReceiptId + '/returns'}
          receiptId={returnReceiptId} userId={userId} canOperate={canOperate} currencyCode={currencyCode} onClose={() => setReturnReceiptId(null)} />}
        {detail && receivingOpen && <form aria-label="Goods receiving" aria-busy={busy} onSubmit={event => void saveReceiving(event)}>
                <button className="btn btn-outline-secondary" type="button" disabled={busy} onClick={() => setReceiving(
                  Object.fromEntries(detail.lines.filter(x => x.remainingQuantity > 0).map(x => [x.id, String(x.remainingQuantity)]))
                )}>Receive all remaining</button>
                <p className="field-help">Enter received quantities. Stock updates when you post.</p>
                <div className="table-responsive">
                  <table className="table table-sm align-middle business-record-table">
                    <thead><tr><th>Product</th><th className="text-end">Remaining</th>
                      <th scope="col">Receive now</th>{roleCode === 'Owner' && <th scope="col" className="text-end">Pending after</th>}</tr></thead>
                    <tbody>{detail.lines.filter(x => x.remainingQuantity > 0).map(line => <tr key={line.id}>
                      <td>{line.name}{line.unitCode && <span className="product-secondary">{line.unitCode}</span>}</td>
                      <td className="text-end">{line.remainingQuantity.toFixed(3)}</td>
                      <td><input className="form-control" type="number" step="0.001" min="0"
                        max={line.remainingQuantity} disabled={busy} aria-label={`Receive ${line.name}`}
                        value={receiving[line.id] ?? ''}
                        onChange={event => setReceiving(value =>
                          ({ ...value, [line.id]: event.target.value }))} />
                        {line.conversionFactor != null && line.conversionFactor !== 1 && Number(receiving[line.id] ?? '') !== 0 &&
                          <small className="d-block mt-1">
                            {baseQuantity(Number(receiving[line.id]), line.conversionFactor) === null
                              ? 'Enter an exact base stock quantity.'
                              : `${baseQuantity(Number(receiving[line.id]), line.conversionFactor)} ${line.baseUnitCode} stock`}
                          </small>}</td>
                      {roleCode === 'Owner' && <td className="text-end">{Number.isFinite(Number(receiving[line.id] ?? '')) &&
                        Number(receiving[line.id] ?? '') >= 0 && Number(receiving[line.id] ?? '') <= line.remainingQuantity
                        ? (Math.round((line.remainingQuantity - Number(receiving[line.id] ?? '')) * 1000) / 1000).toFixed(3) : '—'}</td>}
                    </tr>)}</tbody>
                  </table>
                </div>
                {roleCode === 'Owner' && validReceiving && <p className="purchase-receiving-summary" role="status">
                  {fullReceiving ? 'Complete receiving — all remaining items will be received.' : 'Partial receiving — remaining items can be received later.'}
                </p>}
                <div className="form-footer">
                  <button type="button" className="btn btn-outline-secondary" disabled={busy} onClick={toggleReceiving}>Cancel</button>
                  <button className="btn btn-primary" type="submit" disabled={busy || !validReceiving}>
                    {busy ? 'Processing…' : roleCode === 'Owner' ? 'Confirm & Update Stock' : 'Receive & Post Stock'}
                  </button>
                  <button className="btn btn-outline-secondary" type="submit"
                    data-action="draft" disabled={busy || !validReceiving}>Save Draft</button>
                </div>
              </form>}
      </div>}
    </section>
  )
}
