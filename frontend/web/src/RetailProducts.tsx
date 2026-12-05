import { useEffect, useLayoutEffect, useRef, useState, type FormEvent } from 'react'
import { api, post, SessionExpiredError, UncertainWriteError } from './api'
import { Package, Plus, Search } from 'lucide-react'
import { classificationPath, classificationTrail } from './retailClassification'
import { ActionButton, useActionFeedback } from './ActionFeedback'
import { moneyCents } from './posMoney'
import { MasterLookup } from './LookupDialog'
import GlobalProductPicker, { type AdoptedProduct } from './GlobalProductPicker'
import BulkProductSetup from './BulkProductSetup'
import { useLocalization } from './Localization'

type InventoryMode = 'StockManaged' | 'Untracked'

interface Product {
  inventoryMode?: InventoryMode
  untrackedUnitCost?: number | null
  id: number
  globalProductId?: number | null
  name: string
  sku: string
  barcode: string | null
  imageUrl?: string | null
  categoryId: number
  categoryName: string
  brandId?: number | null
  brandName?: string | null
  unitId: number
  unitCode: string
  conversions?: { unitId: number; factor: number; salePrice?: number | null; unitCode?: string; isActive?: boolean }[]
  salePrice: number
  reorderLevel: number | null
  taxClassification: string
  isActive: boolean
}

interface ProductPage {
  items: Product[]
  total: number
  page: number
  pageSize: number
}

interface CatalogOption {
  id: number
  name: string
  code?: string
  parentId?: number | null
  isActive?: boolean
}

interface CatalogOptions {
  categories: CatalogOption[]
  units: CatalogOption[]
  brands: CatalogOption[]
  defaultInventoryMode?: InventoryMode
  inventoryModesAvailable?: boolean
  canConfigureInventory?: boolean
}

interface ProductForm {
  inventoryMode: InventoryMode
  expectedInventoryMode: InventoryMode
  untrackedUnitCost: string
  originalUnitCost: string
  inventoryChangeReason: string
  name: string
  sku: string
  barcode: string
  categoryId: number
  unitId: number
  conversions: { unitId: number; factor: string; salePrice: string }[]
  brandId: number
  salePrice: string
  reorderLevel: string
  taxClassification: string
  isActive: boolean
}

const initialForm: ProductForm = {
  inventoryMode: 'StockManaged', expectedInventoryMode: 'StockManaged',
  untrackedUnitCost: '', originalUnitCost: '', inventoryChangeReason: '',
  name: '', sku: '', barcode: '', categoryId: 0, unitId: 0, conversions: [], brandId: 0,
  salePrice: '', reorderLevel: '', taxClassification: '', isActive: true
}

function errorMessage(error: unknown): string {
  return error instanceof Error ? error.message : 'Request failed. Please try again.'
}

export default function RetailProducts({ businessId, canOperate, currencyCode, globalCatalogueEnabled = false, simpleEntry = false, onCreated, onCancel }: {
  onCreated?: (product: AdoptedProduct) => void
  onCancel?: () => void
  globalCatalogueEnabled?: boolean
  simpleEntry?: boolean
  businessId: number
  canOperate: boolean
  currencyCode: string
}) {
  const { run } = useActionFeedback()
  const { t } = useLocalization()
  const embedded = !!onCreated
  const initialized = useRef(false)
  const writeLock = useRef(false)
  const [savedId, setSavedId] = useState<number | null>(null)
  const [needsReview, setNeedsReview] = useState(false)
  const [unitReview, setUnitReview] = useState<'none' | 'required' | 'confirmed'>('none')
  const [verificationError, setVerificationError] = useState('')
  const [products, setProducts] = useState<Product[]>([])
  const [options, setOptions] = useState<CatalogOptions>({ categories: [], units: [], brands: [] })
  const [inlineType, setInlineType] = useState<'categories' | 'units' | 'brands' | null>(null)
  const [inlineName, setInlineName] = useState('')
  const [inlineCode, setInlineCode] = useState('')
  const [inlineParent, setInlineParent] = useState(0)
  const [inlineSaving, setInlineSaving] = useState(false)
  const [inlineNeedsReview, setInlineNeedsReview] = useState(false)
  const [inlineError, setInlineError] = useState('')
  const masterDialog = useRef<HTMLDialogElement>(null)
  const masterSaving = useRef(false)
  const [page, setPage] = useState(1)
  const [total, setTotal] = useState(0)
  const [search, setSearch] = useState('')
  const [query, setQuery] = useState('')
  const [status, setStatus] = useState('all')
  const [categoryFilter, setCategoryFilter] = useState(0)
  const [form, setForm] = useState<ProductForm>(initialForm)
  const [editingId, setEditingId] = useState<number | null>(null)
  const [formOpen, setFormOpen] = useState(false)
  const [catalogueOpen, setCatalogueOpen] = useState(false)
  const [bulkSetupOpen, setBulkSetupOpen] = useState(false)
  const [reload, setReload] = useState(0)
  const [loading, setLoading] = useState(true)
  const [optionsLoading, setOptionsLoading] = useState(true)
  const [saving, setSaving] = useState(false)
  const [loadError, setLoadError] = useState('')
  const [optionsError, setOptionsError] = useState('')
  const [optionsReload, setOptionsReload] = useState(0)
  const [skuError, setSkuError] = useState('')
  const firstInput = useRef<HTMLInputElement>(null)

  const basePath = `/businesses/${businessId}/products`

  useEffect(() => {
    const controller = new AbortController()
    let active = true
    setOptionsLoading(true)
    setOptions({ categories: [], units: [], brands: [] })
    setOptionsError('')
    api<CatalogOptions>(basePath + '/options?includeInactiveCategories=true', { signal: controller.signal })
      .then(value => {
        if (!active) return
        setOptions({ ...value, brands: value.brands ?? [] })
        if (embedded && !initialized.current) {
          initialized.current = true
          setForm(newProductForm(value))
          setFormOpen(true)
        }
      })
      .catch(cause => { if (active && !(cause instanceof SessionExpiredError)) setOptionsError(errorMessage(cause)) })
      .finally(() => { if (active) setOptionsLoading(false) })
    return () => { active = false; controller.abort() }
  }, [basePath, optionsReload, embedded])

  useEffect(() => {
    if (embedded) return
    const controller = new AbortController()
    let active = true
    setLoading(true)
    setProducts([])
    setTotal(0)
    setLoadError('')
    const params = new URLSearchParams({
      search: query, status, page: String(page),
      ...(categoryFilter ? { categoryId: String(categoryFilter) } : {})
    })
    api<ProductPage>(basePath + '?' + params, { signal: controller.signal })
      .then(value => {
        if (!active) return
        setProducts(value.items)
        setTotal(value.total)
      })
      .catch(cause => { if (active && !(cause instanceof SessionExpiredError)) setLoadError(errorMessage(cause)) })
      .finally(() => { if (active) setLoading(false) })
    return () => { active = false; controller.abort() }
  }, [basePath, query, status, page, categoryFilter, reload, embedded])

  useEffect(() => { if (formOpen) firstInput.current?.focus() }, [formOpen, editingId])

  useEffect(() => {
    setPage(1)
    setSearch('')
    setQuery('')
    setStatus('all')
    setCategoryFilter(0)
    setFormOpen(false)
    setEditingId(null)
  }, [businessId])

  function newProductForm(options: CatalogOptions): ProductForm {
    return {
      ...initialForm,
      inventoryMode: embedded && options.canConfigureInventory ? 'StockManaged' : options.defaultInventoryMode ?? 'StockManaged',
      categoryId: options.categories.find(item => item.parentId == null && item.isActive && item.name === 'General')?.id
        ?? options.categories.find(item => item.parentId == null && item.isActive)?.id ?? 0,
      unitId: options.units.find(item => item.code === 'ITEM')?.id
        ?? options.units[0]?.id ?? 0
    }
  }

  function startCreate() {
    setUnitReview('none')
    setNeedsReview(false)
    setEditingId(null)
    setInlineType(null)
    setForm(newProductForm(options))
    setSkuError('')
    setFormOpen(true)
  }

  function startEdit(item: Product) {
    setUnitReview('none')
    setNeedsReview(false)
    setEditingId(item.id)
    setInlineType(null)
    setForm({
      inventoryMode: item.inventoryMode ?? 'StockManaged',
      expectedInventoryMode: item.inventoryMode ?? 'StockManaged',
      untrackedUnitCost: item.untrackedUnitCost == null ? '' : String(item.untrackedUnitCost),
      originalUnitCost: item.untrackedUnitCost == null ? '' : String(item.untrackedUnitCost),
      inventoryChangeReason: '',
      name: item.name,
      sku: item.sku,
      barcode: item.barcode ?? '',
      categoryId: item.categoryId,
      unitId: item.unitId,
      conversions: (item.conversions ?? []).map(x => ({ unitId: x.unitId, factor: String(x.factor), salePrice: x.salePrice == null ? '' : String(x.salePrice) })),
      brandId: item.brandId ?? 0,
      salePrice: item.salePrice.toFixed(2),
      reorderLevel: item.reorderLevel == null ? '' : String(item.reorderLevel),
      taxClassification: item.taxClassification,
      isActive: item.isActive
    })
    setSkuError('')
    setFormOpen(true)
  }

  function changeForm<K extends keyof ProductForm>(field: K, value: ProductForm[K]) {
    setForm(previous => ({ ...previous, [field]: value }))
    if (field === 'sku' || field === 'barcode') setSkuError('')
  }

  function changeBaseUnit(id: number) {
    if (id === form.unitId) return
    // The values belong to the previous unit. Retain them for deliberate review,
    // rather than silently clearing prices or reinterpreting stock quantities.
    if (editingId !== null || unitReview !== 'none' || form.salePrice.trim() ||
        form.reorderLevel.trim() || form.untrackedUnitCost.trim() || form.conversions.length)
      setUnitReview('required')
    changeForm('unitId', id)
  }

  const conversionValid = form.conversions.length <= 10 &&
    new Set(form.conversions.map(x => x.unitId)).size === form.conversions.length &&
    form.conversions.every(x => x.unitId > 0 && x.unitId !== form.unitId &&
      Number(x.factor) >= 0.001 && Number(x.factor) <= 9999999.999 &&
      /^\d+(?:\.\d{0,3})?$/.test(x.factor) &&
      (x.salePrice === '' || (moneyCents(x.salePrice) > 0 && moneyCents(x.salePrice) <= 999999999999)))
  function automaticPrice(factor: string) {
    const cents = moneyCents(form.salePrice)
    const scaled = Number(factor) * 1000
    if (!Number.isSafeInteger(cents) || cents <= 0 || !/^\d+(?:\.\d{0,3})?$/.test(factor) ||
        !Number.isFinite(scaled) || scaled < 1 || scaled > 9999999999) return 'Auto'
    const result = (BigInt(cents) * BigInt(Math.round(scaled)) + 500n) / 1000n
    if (result <= 0n || result > 999999999999n) return 'Auto'
    return `${result / 100n}.${String(result % 100n).padStart(2, '0')} ${currencyCode}`
  }

  function changeConversion(index: number, value: Partial<ProductForm['conversions'][number]>) {
    changeForm('conversions', form.conversions.map((x, i) => i === index ? { ...x, ...value } : x))
  }

  const modeChanged = editingId !== null && form.inventoryMode !== form.expectedInventoryMode
  const inventoryValid = (!modeChanged || form.inventoryChangeReason.trim().length >= 10) &&
    (!embedded || form.inventoryMode === 'StockManaged') &&
    (form.untrackedUnitCost === '' || (/^\d+(?:\.\d{1,2})?$/.test(form.untrackedUnitCost) &&
      moneyCents(form.untrackedUnitCost) >= 0 && moneyCents(form.untrackedUnitCost) <= 999999999999))

  async function save(event: FormEvent) {
    event.preventDefault()
    if (!canOperate || writeLock.current || savedId !== null || needsReview || unitReview === 'required' || saving || inlineSaving || inlineType || optionsLoading || !form.categoryId || !form.unitId || !conversionValid || !inventoryValid) return

    writeLock.current = true
    setSaving(true)
    setSkuError('')

    const { inventoryMode, expectedInventoryMode, untrackedUnitCost, originalUnitCost, inventoryChangeReason, ...fields } = form
    const costChanged = untrackedUnitCost !== originalUnitCost
    const body = {
      ...fields,
      ...(options.inventoryModesAvailable && editingId !== null ? { expectedInventoryMode } : {}),
      ...(options.canConfigureInventory ? {
        inventoryMode,
        ...(modeChanged ? { inventoryChangeReason: inventoryChangeReason.trim() } : {}),
        ...(inventoryMode === 'Untracked' && costChanged ? untrackedUnitCost === ''
          ? { clearUntrackedUnitCost: true } : { untrackedUnitCost: Number(untrackedUnitCost) } : {})
      } : {}),
      name: form.name.trim(),
      sku: form.sku.trim().toUpperCase(),
      barcode: form.barcode.trim() || null,
      brandId: form.brandId || null,
      conversions: form.conversions.map(x => ({ unitId: x.unitId, factor: Number(x.factor),
        salePrice: x.salePrice === '' ? null : moneyCents(x.salePrice) / 100 })),
      taxClassification: form.taxClassification.trim().toUpperCase(),
      salePrice: Number(form.salePrice),
      reorderLevel: form.inventoryMode === 'Untracked' || form.reorderLevel.trim() === '' ? null : Number(form.reorderLevel),
      ...(editingId === null ? { isActive: true } : {})
    }

    try {
      const result = await run('Saving product…',
        editingId === null ? embedded || form.inventoryMode === 'Untracked' ? 'Product added.' : 'Product added. Set its opening quantity from Stock when ready.'
          : 'Product updated successfully.', () => editingId === null
            ? post<{ id: number }>(basePath, body)
            : api<{ id: number }>(`${basePath}/${editingId}`, { method: 'PUT', body: JSON.stringify(body) }))
      if (embedded) {
        setSavedId(result.id)
        await verifyCreated(result.id)
        return
      }
      setFormOpen(false)
      setEditingId(null)
      setForm(initialForm)
      setReload(value => value + 1)
    } catch (cause) {
      if (editingId === null && cause instanceof UncertainWriteError) setNeedsReview(true)
      // Shared feedback reports the failure. Only SKU/barcode gets a field hint.
      if (!(cause instanceof SessionExpiredError)) {
        const message = errorMessage(cause)
        if (message.toLowerCase().includes('sku or barcode')) setSkuError(message)
      }
    } finally {
      writeLock.current = false
      setSaving(false)
    }
  }

  async function verifyCreated(id: number) {
    setVerificationError('')
    try {
      const product = await api<AdoptedProduct>(basePath + '/' + id)
      if (!product.isActive) throw new Error('Product is inactive. Review it before selecting.')
      onCreated?.(product)
    } catch (cause) {
      setVerificationError(errorMessage(cause))
    }
  }

  async function retryVerification() {
    if (savedId === null || writeLock.current) return
    writeLock.current = true
    setSaving(true)
    try { await verifyCreated(savedId) }
    finally { writeLock.current = false; setSaving(false) }
  }

  useLayoutEffect(() => {
    if (!inlineType || !formOpen || !canOperate) return
    const dialog = masterDialog.current
    if (!dialog) return
    dialog.showModal()
    dialog.querySelector<HTMLInputElement>('input')?.focus()
    return () => { dialog.close() }
  }, [inlineType, formOpen, canOperate])

  function closeInline() {
    masterDialog.current?.close()
    setInlineType(null)
    setInlineError('')
  }

  function beginInline(type: 'categories' | 'units' | 'brands', parent = 0) {
    setInlineType(type)
    setInlineError('')
    setInlineName('')
    setInlineCode('')
    setInlineParent(parent)
    setInlineNeedsReview(false)
  }

  const masterLabel = inlineType === 'units' ? 'unit' : inlineType === 'brands' ? 'brand' :
    inlineParent === 0 ? 'group' : classificationTrail(options.categories, inlineParent).length === 1 ? 'subgroup' : 'category'
  const inlineValid = inlineName.trim().length >= 2 &&
    inlineName.trim().length <= (inlineType === 'units' ? 60 : 80) &&
    (inlineType !== 'units' || /^[A-Z0-9-]{1,12}$/.test(inlineCode.trim())) &&
    (inlineType !== 'categories' || inlineParent === 0 ||
      options.categories.some(item => item.id === inlineParent && item.isActive))

  async function addInline(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!inlineType || !canOperate || masterSaving.current || inlineSaving || saving || inlineNeedsReview || !inlineValid) return
    masterSaving.current = true
    setInlineError('')
    const type = inlineType
    const name = inlineName.trim()
    const code = inlineCode.trim().toUpperCase()
    const parentId = inlineParent
    setInlineSaving(true)
    let added: { id: number }
    try {
      added = await post<{ id: number }>(`/businesses/${businessId}/${type}`, {
        name,
        ...(type === 'units' ? { code } : {}),
        ...(type === 'categories' ? { parentId: parentId || null } : {})
      })
    } catch (cause) {
      if (cause instanceof UncertainWriteError) setInlineNeedsReview(true)
      else if (!(cause instanceof SessionExpiredError)) setInlineError(errorMessage(cause))
      // Never auto-retry a possibly committed create. Retain inputs for review.
      masterSaving.current = false
      setInlineSaving(false)
      return
    }

    // The master was committed. Close the dialog before the follow-up
    // GET: a failed refresh must not offer a second Create for the same item.
    const field = type === 'categories' ? 'categoryId' : type === 'units' ? 'unitId' : 'brandId'
    const option: CatalogOption = { id: added.id, name, isActive: true,
      ...(type === 'units' ? { code } : {}),
      ...(type === 'categories' ? { parentId: parentId || null } : {}) }
    setOptions(current => ({ ...current, [type]: [...current[type], option] }))
    if (type === 'units') changeBaseUnit(added.id)
    else setForm(current => ({ ...current, [field]: added.id }))
    closeInline()
    setInlineNeedsReview(false)
    setInlineName('')
    setInlineCode('')
    setInlineParent(0)
    try {
      const updated = await api<CatalogOptions>(basePath + '/options?includeInactiveCategories=true')
      setOptions({ ...updated, brands: updated.brands ?? [] })
      setOptionsError('')
    } catch (cause) {
      if (!(cause instanceof SessionExpiredError))
        setOptionsError('Master created and selected, but the options list could not refresh. Use Retry setup.')
    } finally {
      masterSaving.current = false
      setInlineSaving(false)
    }
  }

  const selectedStockUnit = options.units.find(item => item.id === form.unitId)
  const baseUnitLabel = selectedStockUnit?.code ?? selectedStockUnit?.name ?? products.find(item => item.id === editingId)?.unitCode ?? 'base unit'
  const unitSelected = Boolean(selectedStockUnit)
  const activeNodes = options.categories.filter(item => item.isActive)
  const groups = activeNodes.filter(item => item.parentId == null)
  const selectedTrail = classificationTrail(options.categories, form.categoryId)
  const selectedGroup = selectedTrail[0]?.id ?? 0
  const selectedSubgroup = selectedTrail[1]?.id ?? 0
  const selectedCategory = selectedTrail[2]?.id ?? 0
  const subgroups = activeNodes.filter(item => item.parentId === selectedGroup)
  const categories = activeNodes.filter(item => item.parentId === selectedSubgroup && selectedSubgroup > 0)
  const filterTrail = classificationTrail(options.categories, categoryFilter)
  const filterGroup = filterTrail[0]?.id ?? 0
  const filterSubgroup = filterTrail[1]?.id ?? 0
  const filterCategory = filterTrail[2]?.id ?? 0

  return (
    <section className="content-section retail-products business-module-card" aria-label="Product master">
      {!embedded && <div className="masters-heading business-module-heading">
        <h2>Products</h2>
        <div className="business-module-actions">
          {!formOpen && !loading && !loadError && total > 0 && <span className="business-module-count">{total.toLocaleString()} products</span>}
          {canOperate && !formOpen && globalCatalogueEnabled && <button type="button" className="btn btn-outline-primary" onClick={() => setBulkSetupOpen(true)}>Quick Product Setup</button>}
          {canOperate && !formOpen && globalCatalogueEnabled && <button type="button" className="btn btn-outline-secondary" onClick={() => setCatalogueOpen(true)}>Global Catalogue</button>}
          {canOperate && !formOpen && <button type="button" className="btn btn-primary"
            disabled={!!optionsError || optionsLoading} onClick={startCreate}><Plus size={17} /> Add Product</button>}
        </div>
      </div>}
      {embedded && !formOpen && <button type="button" className="btn btn-outline-secondary" onClick={onCancel}>Cancel</button>}
      {embedded && optionsLoading && <p role="status">Loading product setup…</p>}

      {bulkSetupOpen && canOperate && <BulkProductSetup businessId={businessId} currencyCode={currencyCode}
        onClose={() => setBulkSetupOpen(false)} onChanged={() => { setReload(value => value + 1); setOptionsReload(value => value + 1) }}/>}
      {catalogueOpen && canOperate && <GlobalProductPicker businessId={businessId} currencyCode={currencyCode}
        onClose={() => setCatalogueOpen(false)} onSelect={() => { setCatalogueOpen(false); setReload(value => value + 1); setOptionsReload(value => value + 1) }} />}
      {!canOperate && <div className="alert alert-warning" role="status">
        Your subscription is inactive. Products are read-only.
      </div>}
      {loadError && <div className="alert alert-danger" role="alert">
        {loadError} <button type="button" className="btn btn-sm btn-outline-secondary ms-2"
          onClick={() => setReload(value => value + 1)}>Retry</button>
      </div>}
      {optionsError && <div className="alert alert-danger" role="alert">
        {optionsError} <button type="button" className="btn btn-sm btn-outline-secondary ms-2"
          onClick={() => setOptionsReload(value => value + 1)}>Retry setup</button>
      </div>}

      {savedId !== null && embedded && <div role="status" className="mb-2">
        <p>Product saved. Verify it before adding to the order.</p>
        {verificationError && <p role="alert">{verificationError}</p>}
        <button type="button" className="btn btn-primary me-2" disabled={saving} onClick={() => void retryVerification()}>Verify saved product</button>
        <button type="button" className="btn btn-outline-secondary" disabled={saving} onClick={onCancel}>Close</button>
      </div>}
      {formOpen && canOperate && savedId === null && <form className="product-form" aria-busy={saving || inlineSaving} onSubmit={event => void save(event)}>
        <h3>{editingId === null ? 'New product' : 'Edit product'}</h3>
        <fieldset className="form-grid" disabled={saving || inlineSaving || needsReview}>
          <div className="form-wide">
            <label className="form-label" htmlFor="product-name">Product name *</label>
            <input ref={firstInput} id="product-name" className="form-control" required
              minLength={2} maxLength={150} value={form.name}
              onChange={event => changeForm('name', event.target.value)} />
          </div>
          <div>
            <label className="form-label" htmlFor="product-unit">Base stock unit *</label>
            <MasterLookup id="product-unit" title="Select stock unit" value={form.unitId} emptyLabel="Select unit"
              options={[...options.units, ...(!unitSelected && form.unitId > 0
                ? [{ id: form.unitId, name: 'Previous unit (inactive)' }] : [])]}
              disabled={products.some(item => item.id === editingId && item.globalProductId != null)} onChange={changeBaseUnit} />
            {!products.some(item => item.id === editingId && item.globalProductId != null) && <button type="button" className="btn btn-sm btn-link" onClick={() => beginInline('units')}>+ Add unit</button>}
            <p className="field-help mb-0">Stock is counted in this unit. Choose KG for loose weight, LTR for loose liquids, or ITEM for individual packs.</p>
          </div>
          <div>
            <label className="form-label" htmlFor="product-price">Sale price / {baseUnitLabel} ({currencyCode}, optional)</label>
            <input id="product-price" className="form-control" type="number" min={0}
              max={9999999999.99} step="0.01" inputMode="decimal"
              value={form.salePrice} onChange={event => changeForm('salePrice', event.target.value)} />
            <small className="text-muted">Enter the price for one {baseUnitLabel}, not the purchase pack. Leave blank if not for sale yet. Set a positive price before billing.</small>
          </div>
          {options.inventoryModesAvailable && <div className="form-wide">
            <label className="form-label" htmlFor="product-inventory-mode">{t('inventory.title')}</label>
            <select id="product-inventory-mode" className="form-select" value={form.inventoryMode}
              disabled={!options.canConfigureInventory || embedded}
              onChange={event => {
                const mode: InventoryMode = event.target.value === 'Untracked' ? 'Untracked' : 'StockManaged'
                setForm(previous => ({ ...previous, inventoryMode: mode,
                  reorderLevel: mode === 'Untracked' ? '' : previous.reorderLevel,
                  untrackedUnitCost: mode === 'StockManaged' ? '' : previous.untrackedUnitCost }))
              }}>
              <option value="StockManaged">{t('inventory.managed')}</option>
              <option value="Untracked">{t('inventory.untracked')}</option>
            </select>
            {embedded && form.inventoryMode === 'Untracked' && <p role="alert">{t('inventory.purchaseRequiresTracked')}</p>}
            {form.inventoryMode === 'Untracked' && <div className="mt-2">
              <label htmlFor="product-configured-cost" className="form-label">{t('inventory.costPerBaseUnit').replace('{currency}', currencyCode)}</label>
              <input id="product-configured-cost" type="number" min="0" max="9999999999.99" step="0.01" inputMode="decimal"
                className="form-control" disabled={!options.canConfigureInventory} value={form.untrackedUnitCost}
                onChange={event => changeForm('untrackedUnitCost', event.target.value)} />
              <div className="field-help">{t('inventory.costHelp')}</div>
            </div>}
            {modeChanged && <div className="mt-2">
              <label htmlFor="product-mode-reason" className="form-label">{t('inventory.changeReason')}</label>
              <input id="product-mode-reason" className="form-control" required minLength={10} maxLength={200}
                value={form.inventoryChangeReason} onChange={event => changeForm('inventoryChangeReason', event.target.value)} />
              <div className="field-help">{t('inventory.transitionHelp')}</div>
            </div>}
          </div>}
          <div>
            <label className="form-label" htmlFor="product-group">Group *</label>
            <MasterLookup id="product-group" title="Select group" value={selectedGroup} emptyLabel="Select group"
              options={[...groups,
                ...(selectedGroup > 0 && !groups.some(item => item.id === selectedGroup)
                  ? [{ id: selectedGroup, name: 'Previous selection (inactive)' }] : [])]}
              disabled={saving || inlineSaving} onChange={id => changeForm('categoryId', id)} />
            <button type="button" className="btn btn-sm btn-link" onClick={() => beginInline('categories')}>+ Add group</button>
          </div>
          <div>
            <label className="form-label" htmlFor="product-sku">Item code {editingId === null ? '(auto if blank)' : '*'}</label>
            <input id="product-sku" className="form-control" required={editingId !== null} maxLength={50}
              minLength={2} pattern="[a-zA-Z0-9._/-]{2,50}" autoComplete="off"
              aria-invalid={Boolean(skuError)} aria-describedby={skuError ? 'product-code-error' : undefined}
              value={form.sku} onChange={event => changeForm('sku', event.target.value.toUpperCase())} />
            {skuError && <div id="product-code-error" className="field-help text-danger">{skuError}</div>}
          </div>
          <div>
            <label className="form-label" htmlFor="product-barcode">Barcode</label>
            <input id="product-barcode" className="form-control" maxLength={64}
              autoComplete="off" value={form.barcode} readOnly={products.some(item => item.id === editingId && item.globalProductId != null)}
              onChange={event => changeForm('barcode', event.target.value)} />
          </div>
          <div className="form-wide">
            <section aria-label="Alternate units (optional)">
              <strong>Purchase / selling units (optional)</strong>
              <p className="field-help">Use the same units in Purchase and Billing. Example: 1 BOX = 12 ITEM or 1 QTL = 100 KG. Stock always stays in {baseUnitLabel}. Leave the selling price blank to calculate it automatically.</p>
              {form.conversions.length > 0 && <div className="table-responsive">
                <table className="table table-sm align-middle">
                  <thead><tr><th>Unit</th><th>1 unit = how many {baseUnitLabel}?</th><th>Selling price / unit (optional)</th><th>Action</th></tr></thead>
                  <tbody>{form.conversions.map((line, index) => <tr key={index}>
                    <td><MasterLookup id={`product-conversion-unit-${index}`} title={`Alternate unit ${index + 1}`}
                      value={line.unitId} emptyLabel="Select unit"
                      options={[...options.units.filter(x => x.id !== form.unitId &&
                        (x.id === line.unitId || !form.conversions.some(row => row.unitId === x.id))),
                        ...(line.unitId > 0 && !options.units.some(x => x.id === line.unitId)
                          ? [{ id: line.unitId, name: 'Previous unit (inactive)' }] : [])]}
                      onChange={id => changeConversion(index, { unitId: id, factor: '', salePrice: '' })} /></td>
                    <td><input className="form-control form-control-sm" type="number" inputMode="decimal"
                      aria-label={`Conversion factor ${index + 1}`} min="0.001" max="9999999.999" step="0.001"
                      required value={line.factor} onChange={event => changeConversion(index, { factor: event.target.value })} />
                      {line.unitId > 0 && Number(line.factor) > 0 && Number.isFinite(Number(line.factor)) &&
                        <small className="d-block mt-1">1 {options.units.find(unit => unit.id === line.unitId)?.code ?? options.units.find(unit => unit.id === line.unitId)?.name ?? 'alternate unit'} = {line.factor} {baseUnitLabel}</small>}</td>
                    <td><input className="form-control form-control-sm" type="number" inputMode="decimal"
                      aria-label={`Alternate selling price ${index + 1}`} min="0.01" max="9999999999.99" step="0.01"
                      placeholder={automaticPrice(line.factor)} value={line.salePrice}
                      onChange={event => changeConversion(index, { salePrice: event.target.value })} /></td>
                    <td><button type="button" className="btn btn-sm btn-outline-secondary"
                      onClick={() => changeForm('conversions', form.conversions.filter((_, i) => i !== index))}>Remove</button></td>
                  </tr>)}</tbody>
                </table>
              </div>}
              <button type="button" className="btn btn-sm btn-outline-secondary"
                disabled={!form.unitId || form.conversions.length >= 10 ||
                  !options.units.some(x => x.id !== form.unitId && !form.conversions.some(row => row.unitId === x.id))}
                onClick={() => changeForm('conversions', [...form.conversions, { unitId: 0, factor: '', salePrice: '' }])}>
                + Add alternate unit
              </button>
              {!conversionValid && <p className="field-help">Choose a different unit and enter a valid quantity and price.</p>}
            </section>
          </div>
          <details className="form-wide product-extra-details" open={!simpleEntry || editingId !== null ? true : undefined}
            onInvalid={event => { event.currentTarget.open = true }}>
            <summary>{t('product.moreDetails')}</summary>
            <div className="form-grid">
          {selectedGroup > 0 && <div>
            <label className="form-label" htmlFor="product-subgroup">Subgroup (optional)</label>
            <MasterLookup id="product-subgroup" title="Select subgroup" value={selectedSubgroup} emptyLabel="No subgroup"
              options={[{ id: 0, name: 'No subgroup' }, ...subgroups,
                ...(selectedSubgroup > 0 && !subgroups.some(item => item.id === selectedSubgroup)
                  ? [{ id: selectedSubgroup, name: 'Previous selection (inactive)' }] : [])]}
              disabled={saving || inlineSaving} onChange={id => changeForm('categoryId', id || selectedGroup)} />
            <button type="button" className="btn btn-sm btn-link" onClick={() => beginInline('categories', selectedGroup)}>+ Add subgroup</button>
          </div>}
          {selectedSubgroup > 0 && <div>
            <label className="form-label" htmlFor="product-category">Category (optional)</label>
            <MasterLookup id="product-category" title="Select category" value={selectedCategory} emptyLabel="No category"
              options={[{ id: 0, name: 'No category' }, ...categories,
                ...(selectedCategory > 0 && !categories.some(item => item.id === selectedCategory)
                  ? [{ id: selectedCategory, name: 'Previous selection (inactive)' }] : [])]}
              disabled={saving || inlineSaving} onChange={id => changeForm('categoryId', id || selectedSubgroup)} />
            <button type="button" className="btn btn-sm btn-link"
              onClick={() => beginInline('categories', selectedSubgroup)}>+ Add category</button>
          </div>}
          <div>
            <label className="form-label" htmlFor="product-brand">Brand (optional)</label>
            <MasterLookup id="product-brand" title="Select brand" value={form.brandId} emptyLabel="No brand"
              options={[{ id: 0, name: 'No brand' }, ...options.brands,
                ...(form.brandId > 0 && !options.brands.some(item => item.id === form.brandId)
                  ? [{ id: form.brandId, name: 'Previous selection (inactive)' }] : [])]}
              disabled={saving || inlineSaving} onChange={id => changeForm('brandId', id)} />
            <button type="button" className="btn btn-sm btn-link" onClick={() => beginInline('brands')}>+ Add brand</button>
          </div>
          <div>
            <label className="form-label" htmlFor="product-reorder">Low stock alert</label>
            <input id="product-reorder" className="form-control" type="number" min="0"
              max="9999999999.999" step="0.001" inputMode="decimal"
              disabled={form.inventoryMode === 'Untracked'}
              value={form.reorderLevel} onChange={event => changeForm('reorderLevel', event.target.value)} />
            <div className="field-help">Quantity in {baseUnitLabel}. Leave blank to disable.</div>
          </div>
            </div>
          </details>
          {editingId !== null && <div className="form-check form-wide">
            <input id="product-status" type="checkbox" className="form-check-input" checked={form.isActive}
              onChange={event => changeForm('isActive', event.target.checked)} />
            <label className="form-check-label" htmlFor="product-status">Active</label>
          </div>}
          {unitReview !== 'none' && <div className="form-wide">
            <div className="field-help">Base stock unit changed. Previous rates, stock alert, configured cost and alternate unit factors may no longer be correct. Review them for {baseUnitLabel} before saving.</div>
            <label className="form-check d-flex align-items-start gap-2">
              <input id="product-unit-review" type="checkbox" className="form-check-input"
                checked={unitReview === 'confirmed'} onChange={event => setUnitReview(event.target.checked ? 'confirmed' : 'required')} />
              <span>I have reviewed the values for the selected base unit.</span>
            </label>
          </div>}
        </fieldset>
        {needsReview && <p role="alert">Creation status is unknown. Close and search My Products before attempting to create this item again.</p>}
        <div className="form-footer">
          <button type="button" className="btn btn-outline-secondary" disabled={saving || inlineSaving}
            onClick={() => {
              if (embedded) onCancel?.()
              else {
                if (needsReview) {
                  const term = form.barcode.trim() || form.sku.trim() || form.name.trim()
                  setSearch(term); setQuery(term); setStatus('all'); setCategoryFilter(0); setPage(1)
                  setReload(value => value + 1)
                }
                setFormOpen(false); setSkuError(''); setNeedsReview(false)
              }
            }}>{needsReview && !embedded ? 'Review My Products' : 'Cancel'}</button>
          <ActionButton busy={saving} disabled={needsReview || unitReview === 'required' || optionsLoading || inlineSaving || !!inlineType || !form.categoryId || !form.unitId || !conversionValid || !inventoryValid}>Save product</ActionButton>
        </div>
      </form>}

      {formOpen && canOperate && inlineType && <dialog ref={masterDialog} className="entry-dialog"
        aria-labelledby="master-dialog-heading"
        onCancel={event => { event.preventDefault(); if (!masterSaving.current) closeInline() }}
        onKeyDownCapture={event => {
          if (event.key === 'Escape') {
            event.preventDefault()
            event.stopPropagation()
            if (!masterSaving.current) closeInline()
          }
        }}>
        <h3 id="master-dialog-heading" className="h5 mb-3">Add {masterLabel}</h3>
        <form aria-busy={inlineSaving} onSubmit={event => void addInline(event)}>
          <fieldset disabled={inlineSaving || inlineNeedsReview}>
            {inlineType === 'categories' && inlineParent > 0 && <p className="small mb-2">{masterLabel === 'subgroup' ? 'Group' : 'Subgroup'}: {classificationPath(options.categories, inlineParent)}</p>}
            <label className="form-label" htmlFor="inline-master-name">Name *</label>
            <input id="inline-master-name" className="form-control" required minLength={2} maxLength={inlineType === 'units' ? 60 : 80}
              value={inlineName} onChange={event => setInlineName(event.target.value)} />
            {inlineType === 'units' && <div className="mt-3">
              <label className="form-label" htmlFor="inline-master-code">Unit code *</label>
              <input id="inline-master-code" className="form-control" required maxLength={12}
                value={inlineCode} onChange={event => setInlineCode(event.target.value.toUpperCase())} />
            </div>}
          </fieldset>
          {inlineError && <p role="alert" className="text-danger small mt-2">{inlineError}</p>}
          {inlineNeedsReview && <p role="alert" className="alert alert-warning mt-2">
            Creation status is unknown. Check Product Masters before attempting this again.
          </p>}
          <div className="d-flex justify-content-end gap-2 mt-3">
            <button type="button" className="btn btn-outline-secondary" disabled={inlineSaving} onClick={closeInline}>Cancel</button>
            <ActionButton busy={inlineSaving} busyLabel="Adding…" disabled={!inlineValid || inlineNeedsReview || saving}>Add & select</ActionButton>
          </div>
        </form>
      </dialog>}

      {!embedded && !formOpen && <>
        <form className="product-filters" onSubmit={event => {
          event.preventDefault()
          setPage(1)
          setQuery(search.trim())
        }}>
          <div className="product-filter-search">
            <label className="visually-hidden" htmlFor="product-search">Product name, SKU or barcode</label>
            <Search className="business-filter-icon" size={18} aria-hidden="true" />
            <input id="product-search" className="form-control" type="search"
              placeholder="Search name, SKU or scan barcode"
              maxLength={150} value={search} onChange={event => setSearch(event.target.value)} />
          </div>
          <div>
            <label className="visually-hidden" htmlFor="product-filter-status">Status</label>
            <select id="product-filter-status" className="form-select" value={status}
              onChange={event => { setPage(1); setStatus(event.target.value) }}>
              <option value="all">All statuses</option>
              <option value="active">Active</option>
              <option value="inactive">Inactive</option>
            </select>
          </div>
          <div>
            <label className="visually-hidden" htmlFor="product-filter-group">Group</label>
            <MasterLookup id="product-filter-group" title="Filter groups" value={filterGroup} emptyLabel="All groups"
              options={[{ id: 0, name: 'All groups' }, ...options.categories.filter(item => item.parentId == null)
                .map(item => ({ id: item.id, name: item.name + (item.isActive ? '' : ' (inactive)') }))]}
              onChange={id => { setPage(1); setCategoryFilter(id) }} />
          </div>
          {filterGroup > 0 && <div>
            <label className="visually-hidden" htmlFor="product-filter-subgroup">Subgroup</label>
            <MasterLookup id="product-filter-subgroup" title="Filter subgroups" value={filterSubgroup} emptyLabel="All subgroups"
              options={[{ id: 0, name: 'All subgroups' }, ...options.categories.filter(item => item.parentId === filterGroup && filterGroup > 0)
                .map(item => ({ id: item.id, name: item.name + (item.isActive ? '' : ' (inactive)') }))]}
              onChange={id => { setPage(1); setCategoryFilter(id || filterGroup) }} />
          </div>}
          {filterSubgroup > 0 && <div>
            <label className="visually-hidden" htmlFor="product-filter-category">Category</label>
            <MasterLookup id="product-filter-category" title="Filter categories" value={filterCategory} emptyLabel="All categories"
              options={[{ id: 0, name: 'All categories' }, ...options.categories.filter(item => item.parentId === filterSubgroup && filterSubgroup > 0)
                .map(item => ({ id: item.id, name: item.name + (item.isActive ? '' : ' (inactive)') }))]}
              onChange={id => { setPage(1); setCategoryFilter(id || filterSubgroup) }} />
          </div>}
          <button type="submit" className="btn btn-outline-secondary">Search</button>
        </form>

        {loading ? <div className="business-module-loading" role="status">Loading products…</div>
          : loadError ? null : products.length === 0 ? <div className="business-empty-state" role="status">
            <Package size={28} /><strong>{query || status !== 'all' || categoryFilter
              ? 'No matching products' : 'No products yet'}</strong>
            <p>{query || status !== 'all' || categoryFilter
              ? 'Adjust the name, status or category filters to find your product.'
              : 'Add your first product using the button above. Opening stock is managed in Inventory.'}</p>
          </div> : <div className="table-responsive">
            <table className="table table-sm align-middle business-record-table">
              <thead><tr><th scope="col">Product</th><th scope="col" className="product-detail-column">SKU / barcode</th>
                <th scope="col" className="product-detail-column">Category / unit</th><th scope="col" className="text-end">Sale price</th>
                <th scope="col" className="product-status-column">Status</th>{canOperate && <th scope="col" className="text-end">Action</th>}</tr></thead>
              <tbody>{products.map(item => <tr key={item.id}>
                <td>{item.imageUrl && <a href={item.imageUrl} target="_blank" rel="noreferrer"
                  aria-label={`Open photo of ${item.name}`} className="float-start me-2">
                  <img src={item.imageUrl} alt="" width={48} height={48} loading="lazy" referrerPolicy="no-referrer"
                    className="object-fit-contain rounded border bg-white" />
                </a>}<strong>{item.name}</strong>
                  {item.brandName && <small className="product-secondary">{item.brandName}</small>}
                  <small className="product-mobile-meta">
                    <span>{item.sku}</span>
                    <span className={`business-record-status ${item.isActive ? 'is-active' : 'is-inactive'}`}>
                      {item.isActive ? 'Active' : 'Inactive'}
                    </span>
                  </small>
                </td>
                <td className="product-detail-column"><span>{item.sku}</span>{item.barcode && <small className="product-secondary">{item.barcode}</small>}</td>
                <td className="product-detail-column">{item.categoryName}<small className="product-secondary">{item.unitCode}</small></td>
                <td className="text-end text-nowrap">{currencyCode} {item.salePrice.toFixed(2)}</td>
                <td className="product-status-column"><span className={`business-record-status ${item.isActive ? 'is-active' : 'is-inactive'}`}>
                  {item.isActive ? 'Active' : 'Inactive'}</span></td>
                {canOperate && <td className="text-end"><button type="button"
                  className="btn btn-sm btn-outline-secondary" onClick={() => startEdit(item)}>Edit</button></td>}
              </tr>)}</tbody>
            </table>
          </div>}

        {!loading && !loadError && total > 20 && <div className="masters-pages">
          <span className="small text-secondary">Page {page} of {Math.ceil(total / 20)}</span>
          <div className="btn-group">
            <button className="btn btn-sm btn-outline-secondary" type="button" disabled={page === 1}
              onClick={() => setPage(value => value - 1)}>Previous</button>
            <button className="btn btn-sm btn-outline-secondary" type="button" disabled={page * 20 >= total}
              onClick={() => setPage(value => value + 1)}>Next</button>
          </div>
        </div>}
      </>}
    </section>
  )
}
