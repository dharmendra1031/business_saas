// Real HTTPS + SQL Server only. Requires the dedicated SQL mixed-inventory test fixture.
import assert from 'node:assert/strict'
import { mkdir } from 'node:fs/promises'
import { fileURLToPath } from 'node:url'
import { chromium } from 'playwright'

const food = process.argv.includes('--food-01')
const fixture = food
  ? { email: 'sql-shop-snacks@example.test', name: 'QA Food & Snacks Shop', type: 'RESTAURANT' }
  : { email: 'sql-mixed-inventory-owner@example.test', name: 'SQL Mixed Inventory', type: 'RETAIL' }
const base = 'https://127.0.0.1:5173'
const output = new URL(food ? '../qa-acceptance/food-01/' : '../qa-acceptance/', import.meta.url)
await mkdir(output, { recursive: true })
const browser = await chromium.launch({ headless: true, executablePath: process.env.RETAIL_QA_BROWSER })
try {
  const context = await browser.newContext({ ignoreHTTPSErrors: true, viewport: { width: 1366, height: 780 } })
  const page = await context.newPage()
  const errors = []
  page.on('pageerror', error => errors.push(error.message))
  const get = async path => {
    const response = await context.request.get(base + '/api' + path)
    assert.equal(response.status(), 200, path)
    return response.json()
  }
  await page.goto(base)
  await page.getByRole('heading', { name: 'Sign in' }).waitFor()
  await page.getByLabel('Email address').fill(fixture.email)
  await page.getByLabel('Password').fill('TestPassword123!')
  const login = page.waitForResponse(r => r.url().endsWith('/api/auth/login') && r.request().method() === 'POST')
  await page.getByRole('button', { name: /^Sign in/ }).click()
  assert.equal((await login).status(), 204)
  const businesses = await get('/businesses')
  assert.equal(businesses.length, 1)
  assert.equal(businesses[0].name, fixture.name)
  assert.equal(businesses[0].typeCode, fixture.type)
  if (food) assert.equal(businesses[0].businessSubtypeId, 101)
  assert.equal(businesses[0].roleCode, 'Owner')
  const prefix = '/businesses/' + businesses[0].id
  const dashboard = await get(prefix + '/dashboard')
  const location = dashboard.locations.find(x => x.code === 'MAIN')
  assert.ok(location)
  const locationId = location.id
  const settings = await get(prefix + '/billing-settings')
  assert.equal(settings.inventoryModesAvailable, true, 'inventory release must be enabled')
  const options = await get(prefix + '/products/options')
  assert.equal(options.canConfigureInventory, true)
  if (food) assert.equal(dashboard.business.retailWorkspace, true)
  async function arrange(path, method, data) {
    const response = await context.request[method](base + '/api' + path, {
      headers: { 'X-CSRF-TOKEN': (await get('/auth/csrf')).token }, data
    })
    assert.ok(response.ok(), 'Fixture arrangement failed: ' + path + ' ' + response.status())
    return response.json()
  }
  if (food) {
    // Reuse the actual provisioned FOOD-01 tenant after its first-sale shift closes.
    // Arrange a separate priced stock item so the raw material remains untouched.
    const tracked = await arrange(prefix + '/products', 'post', {
      name: 'Mixed item 0', sku: 'MIX-0', salePrice: 10, inventoryMode: 'StockManaged',
      categoryId: options.categories[0].id, unitId: options.units[0].id
    })
    await arrange(prefix + '/stock/locations/' + locationId + '/opening/bulk', 'post', {
      items: [{ productId: tracked.id, quantity: 5, openingUnitCost: 4 }]
    })
    await arrange(prefix + '/cash-register/open', 'post', {
      locationId, openingCash: 100, requestKey: 'food-01-advanced-browser-register'
    })
  }
  const savedDefault = await context.request.put(base + '/api' + prefix + '/billing-settings', {
    headers: { 'X-CSRF-TOKEN': (await get('/auth/csrf')).token },
    data: { cashSalesEnabled: settings.cashSalesEnabled, creditSalesEnabled: true,
      expectedRevision: settings.revision, defaultInventoryMode: 'Untracked', reason: 'Browser inventory default acceptance' }
  })
  assert.equal(savedDefault.status(), 200)
  await page.reload()
  await page.locator('.app-sidebar').getByRole('button', { name: 'Products', exact: true }).click()
  await page.getByRole('button', { name: 'Add Product' }).click()
  await page.locator('#product-name').fill('Browser Nonstock Service')
  await page.locator('#product-sku').fill('BROWSER-MIX-SERVICE')
  await page.locator('#product-price').fill('10')
  assert.equal(await page.locator('#product-inventory-mode').inputValue(), 'Untracked')
  await page.locator('#product-configured-cost').fill('4')
  const created = page.waitForResponse(r => r.url().endsWith(prefix + '/products') && r.request().method() === 'POST')
  await page.getByRole('button', { name: 'Save product', exact: true }).click()
  const creation = await created
  assert.equal(creation.status(), 201)
  const product = await creation.json()
  const detail = await get(prefix + '/products/' + product.id)
  assert.equal(detail.inventoryMode, 'Untracked')
  assert.equal(detail.untrackedUnitCost, 4)

  const stockPath = prefix + '/stock/locations/' + locationId
  const trackedStock = async () => {
    const rows = (await get(stockPath + '?search=Mixed%20item%200')).items
    assert.equal(rows.length, 1)
    return rows[0].quantity
  }
  const noStock = async () => assert.equal((await get(stockPath + '?search=Browser%20Nonstock%20Service')).items.length, 0)
  const register = await get(prefix + '/cash-register/current?locationId=' + locationId)
  assert.ok(register.session)
  const summaryPath = prefix + '/cash-register/' + register.session.id + '/summary?locationId=' + locationId
  const cash = async () => (await get(summaryPath)).expectedCash
  const startingCash = await cash()
  const startingStock = await trackedStock()
  assert.ok(startingStock >= 2, 'The fixture must cover exchange and credit sales')
  await noStock()
  await page.locator('.app-sidebar').getByRole('button', { name: 'Open POS Checkout', exact: true }).click()
  await page.getByRole('region', { name: 'Point of Sale checkout' }).waitFor()
  // A single-location business auto-selects its only branch; the dropdown
  // is intentionally rendered only when multiple branches are available.
  if (dashboard.locations.length === 1) {
    assert.equal(dashboard.locations[0].id, locationId)
    await page.locator('.pos-location-field').getByText(location.name, { exact: true }).waitFor()
    assert.equal(await page.locator('#pos-location').count(), 0)
  } else {
    await page.locator('#pos-location').click()
    await page.locator('#pos-location-search-option-' + locationId).click()
  }

  async function add(code, name) {
    await page.getByLabel('Search product or scan barcode').fill(code)
    await page.getByRole('button', { name: 'Add exact barcode or SKU' }).click()
    await page.getByRole('spinbutton', { name: 'Quantity of ' + name }).waitFor()
  }
  async function checkout(total) {
    await page.getByRole('button', { name: /Pay \/ Checkout/ }).click()
    await page.getByRole('dialog', { name: 'Complete Payment' }).waitFor()
    await page.getByLabel('Cash received').fill(String(total))
    const posted = page.waitForResponse(r => r.url().endsWith('/cash-sales') && r.request().method() === 'POST')
    await page.getByRole('button', { name: 'Save Only' }).click()
    const response = await posted
    assert.equal(response.status(), 200)
    const receipt = await response.json()
    assert.equal(receipt.total, total)
    assert.equal(receipt.locationId, locationId, 'Checkout must use the selected or automatic branch')
    assert.equal(response.request().postDataJSON().locationId, locationId)
    await page.getByRole('button', { name: 'New sale' }).waitFor()
    return receipt
  }
  await add('BROWSER-MIX-SERVICE', 'Browser Nonstock Service')
  const standalone = await checkout(10)
  assert.equal(standalone.lines[0].inventoryMode, 'Untracked')
  assert.equal(await trackedStock(), startingStock)
  assert.equal(await cash(), startingCash + 10)
  await noStock()
  await page.getByRole('button', { name: 'New sale' }).click()
  await add('BROWSER-MIX-SERVICE', 'Browser Nonstock Service')
  await add('MIX-0', 'Mixed item 0')
  await page.screenshot({ path: fileURLToPath(new URL('mixed-inventory-cart.png', output)), fullPage: true })
  // Holding a mixed basket must not post cash or inventory.
  const heldPath = prefix + '/held-bills'
  const holdPosted = page.waitForResponse(r => r.url().endsWith(heldPath) && r.request().method() === 'POST')
  await page.getByRole('button', { name: 'Hold bill', exact: true }).click()
  const holdResponse = await holdPosted
  assert.equal(holdResponse.status(), 200)
  const held = await holdResponse.json()
  assert.deepEqual(holdResponse.request().postDataJSON().items.map(x => x.expectedInventoryMode).sort(),
    ['StockManaged', 'Untracked'])
  await page.getByText('Your basket is empty', { exact: true }).waitFor()
  assert.equal(await cash(), startingCash + 10)
  assert.equal(await trackedStock(), startingStock)
  await noStock()
  await page.getByRole('button', { name: 'Held bills', exact: true }).click()
  await page.getByRole('dialog', { name: 'Held bills' }).getByRole('button', { name: 'Resume #' + held.id }).click()
  await page.getByRole('spinbutton', { name: 'Quantity of Browser Nonstock Service' }).waitFor()
  await page.getByRole('spinbutton', { name: 'Quantity of Mixed item 0' }).waitFor()
  await page.reload()
  await page.locator('.app-sidebar').getByRole('button', { name: 'Open POS Checkout', exact: true }).click()
  for (const name of ['Browser Nonstock Service', 'Mixed item 0']) {
    const qty = page.getByRole('spinbutton', { name: 'Quantity of ' + name })
    await qty.waitFor()
    assert.equal(await qty.inputValue(), '1')
  }
  assert.equal((await get(heldPath + '?locationId=' + locationId)).some(x => x.id === held.id), false)
  assert.equal(await cash(), startingCash + 10)
  assert.equal(await trackedStock(), startingStock)
  await noStock()
  await page.screenshot({ path: fileURLToPath(new URL('mixed-inventory-resumed-cart.png', output)), fullPage: true })
  console.log('PASS mixed held bill resume and reload without stock or cash posting')
  const mixed = await checkout(20)
  assert.deepEqual(mixed.lines.map(x => x.inventoryMode).sort(), ['StockManaged', 'Untracked'])
  assert.equal(await trackedStock(), startingStock - 1)
  assert.equal(await cash(), startingCash + 30)
  await noStock()
  await page.getByRole('button', { name: 'New sale' }).click()
  await page.getByRole('button', { name: 'Exit POS' }).click()
  await page.locator('.app-sidebar .nav-entry').filter({ hasText: 'Sales & Returns' }).click()
  await page.getByLabel('Invoice / customer').fill(String(mixed.id))
  await page.getByRole('button', { name: 'Search', exact: true }).click()
  await page.getByRole('button', { name: 'Receipt #' + mixed.id, exact: true }).click()
  await page.getByRole('button', { name: 'Estimate return' }).click()
  await page.getByLabel('Return quantity for Browser Nonstock Service').fill('1')
  await page.getByLabel('Return quantity for Mixed item 0').fill('1')
  await page.getByRole('button', { name: 'Calculate estimate' }).click()
  await page.getByText('Estimated return amount: INR 20.00').waitFor()
  await page.getByText('Browser Nonstock Service — Financial adjustment only — no stock restoration', { exact: true }).waitFor()
  assert.equal(await page.getByLabel('Stock disposition — Browser Nonstock Service').count(), 0)
  await page.getByLabel('Stock disposition — Mixed item 0').selectOption('restock')
  await page.getByLabel('Return reason').fill('Mixed inventory browser refund')
  await page.getByRole('checkbox', { name: /cash refund has already been settled/ }).check()
  const refunded = page.waitForResponse(r => r.url().endsWith('/cash-sales/business-receipts/' + mixed.id + '/returns') && r.request().method() === 'POST')
  await page.getByRole('button', { name: 'Record return', exact: true }).click()
  const refundResponse = await refunded
  assert.equal(refundResponse.status(), 200)
  assert.equal((await refundResponse.json()).total, 20)
  const sent = refundResponse.request().postDataJSON()
  const nonstockLine = mixed.lines.find(x => x.inventoryMode === 'Untracked')
  const trackedLine = mixed.lines.find(x => x.inventoryMode === 'StockManaged')
  assert.equal(sent.lines.find(x => x.lineId === nonstockLine.id).restock, false)
  assert.equal(sent.lines.find(x => x.lineId === trackedLine.id).restock, true)
  assert.equal(await trackedStock(), startingStock)
  assert.equal(await cash(), startingCash + 10)
  await noStock()
  await page.getByText(/Return #\d+ recorded: INR 20\.00/).waitFor()
  await page.screenshot({ path: fileURLToPath(new URL('mixed-inventory-return.png', output)), fullPage: true })
  // Exercise remaining financial flows in the same real browser and fixture.
  async function openReceipt(id) {
    await page.getByLabel('Invoice / customer').fill(String(id))
    await page.getByRole('button', { name: 'Search', exact: true }).click()
    await page.getByRole('button', { name: 'Receipt #' + id, exact: true }).click()
  }
  await page.getByRole('button', { name: 'Back to receipts' }).click()
  await openReceipt(standalone.id)
  await page.getByRole('button', { name: 'Estimate exchange' }).click()
  await page.getByLabel('Exchange quantity for Browser Nonstock Service').fill('1')
  assert.equal(await page.getByLabel('Exchange condition for Browser Nonstock Service').count(), 0)
  for (const [sku, name] of [['MIX-0', 'Mixed item 0'], ['BROWSER-MIX-SERVICE', 'Browser Nonstock Service']]) {
    await page.getByRole('button', { name: 'Add replacement' }).click()
    const lookup = page.getByRole('dialog', { name: 'Replacement products' })
    await lookup.getByLabel('Search product, SKU or barcode').fill(sku)
    await lookup.getByRole('button', { name: new RegExp(sku + '\\b') }).click()
    await page.getByLabel('Replacement quantity for ' + name).fill('1')
  }
  await page.getByRole('button', { name: 'Calculate exchange' }).click()
  await page.getByText('Estimated collection: INR 10.00').waitFor()
  assert.equal(await cash(), startingCash + 10)
  assert.equal(await trackedStock(), startingStock)
  await page.getByLabel('Exchange reason').fill('Mixed inventory replacement acceptance')
  const exchangeButton = page.getByRole('button', { name: 'Record exchange', exact: true })
  assert.equal(await exchangeButton.isEnabled(), false)
  await page.getByRole('checkbox', { name: 'I confirm the stated cash has been collected.' }).check()
  const exchangePosted = page.waitForResponse(r => r.url().endsWith('/cash-sales/business-receipts/' + standalone.id + '/exchanges') && r.request().method() === 'POST')
  await exchangeButton.click()
  const exchangeResponse = await exchangePosted
  assert.equal(exchangeResponse.status(), 200)
  const exchange = await exchangeResponse.json()
  assert.equal(exchange.returnTotal, 10)
  assert.equal(exchange.replacementTotal, 20)
  assert.equal(exchange.difference, 10)
  const exchangeRequest = exchangeResponse.request().postDataJSON()
  assert.equal(exchangeRequest.returns[0].restock, false)
  assert.deepEqual(exchangeRequest.replacements.map(x => x.expectedInventoryMode).sort(), ['StockManaged', 'Untracked'])
  const replacement = await get(prefix + '/cash-sales/business-receipts/' + exchange.replacementSaleId + '?locationId=' + locationId)
  assert.deepEqual(replacement.lines.map(x => x.inventoryMode).sort(), ['StockManaged', 'Untracked'])
  assert.equal(await cash(), startingCash + 20)
  assert.equal(await trackedStock(), startingStock - 1)
  await noStock()
  await page.getByText(/Exchange recorded: Return #\d+, replacement invoice #\d+/).waitFor()
  console.log('PASS mixed exchange settlement and replacement inventory modes')

  // Arrange a new test customer, then exercise credit checkout and repayment through the UI.
  const customerName = 'Browser Mixed Credit Customer'
  const customer = await arrange(prefix + '/customers', 'post', { name: customerName })
  await arrange(prefix + '/customers/' + customer.id + '/credit-limit', 'put',
    { limit: 100, expectedLimit: 0, reason: 'Mixed credit acceptance limit' })
  await page.locator('.app-sidebar').getByRole('button', { name: 'Open POS Checkout', exact: true }).click()
  await page.getByRole('region', { name: 'Point of Sale checkout' }).waitFor()
  await add('BROWSER-MIX-SERVICE', 'Browser Nonstock Service')
  await page.getByRole('spinbutton', { name: 'Quantity of Browser Nonstock Service' }).fill('2')
  await add('MIX-0', 'Mixed item 0')
  await page.getByRole('button', { name: 'Select customer' }).click()
  await page.getByLabel('Customer name or phone').fill(customerName)
  await page.getByRole('dialog', { name: 'Search customers' }).getByRole('button', { name: new RegExp('^' + customerName) }).click()
  await page.getByLabel('Payment method').selectOption('Credit')
  await page.getByLabel('Due date').fill(new Date(Date.now() + 7 * 86400000).toISOString().slice(0, 10))
  await page.getByRole('checkbox', { name: 'Confirm unpaid credit sale' }).check()
  const creditPosted = page.waitForResponse(r => r.url().endsWith('/credit-sales') && r.request().method() === 'POST')
  await page.getByRole('button', { name: 'Record credit sale' }).click()
  const creditResponse = await creditPosted
  assert.equal(creditResponse.status(), 200)
  const credit = await creditResponse.json()
  assert.equal(credit.customerId, customer.id)
  assert.equal(credit.locationId, locationId)
  assert.equal(credit.outstanding, 30)
  assert.deepEqual(credit.lines.map(x => x.inventoryMode).sort(), ['StockManaged', 'Untracked'])
  assert.equal(await cash(), startingCash + 20)
  assert.equal(await trackedStock(), startingStock - 2)
  await page.getByRole('button', { name: 'New sale' }).click()
  await page.getByRole('button', { name: 'Exit POS' }).click()
  await page.locator('.app-sidebar .nav-entry').filter({ hasText: 'Sales & Returns' }).click()
  await openReceipt(credit.id)
  await page.getByRole('button', { name: 'Estimate return' }).click()
  await page.getByLabel('Return quantity for Browser Nonstock Service').fill('1')
  await page.getByLabel('Return quantity for Mixed item 0').fill('1')
  await page.getByRole('button', { name: 'Calculate estimate' }).click()
  await page.getByText('Estimated return amount: INR 20.00').waitFor()
  assert.equal(await page.getByLabel('Stock disposition — Browser Nonstock Service').count(), 0)
  await page.getByLabel('Stock disposition — Mixed item 0').selectOption('restock')
  await page.getByLabel('Return reason').fill('Mixed inventory credit adjustment')
  await page.getByRole('checkbox', { name: /reduction of unpaid credit/ }).check()
  const creditPath = prefix + '/credit-sales/business-invoices/' + credit.id
  const creditReturnPosted = page.waitForResponse(r => r.url().endsWith(creditPath + '/returns') && r.request().method() === 'POST')
  await page.getByRole('button', { name: 'Record credit return' }).click()
  const creditReturn = await creditReturnPosted
  assert.equal(creditReturn.status(), 200)
  assert.equal((await creditReturn.json()).total, 20)
  const creditReturnLines = creditReturn.request().postDataJSON().lines
  for (const line of credit.lines)
    assert.equal(creditReturnLines.find(x => x.lineId === line.id).restock, line.inventoryMode === 'StockManaged')
  assert.equal((await get(creditPath + '?locationId=' + locationId)).outstanding, 10)
  assert.equal(await cash(), startingCash + 20)
  assert.equal(await trackedStock(), startingStock - 1)
  await noStock()
  await page.getByText(/Return #\d+ recorded: INR 20\.00/).waitFor()
  await page.screenshot({ path: fileURLToPath(new URL('mixed-inventory-credit-return.png', output)), fullPage: true })
  await page.locator('.app-sidebar .nav-entry').filter({ hasText: 'Customers' }).click()
  await page.getByLabel('Search customers').fill(customerName)
  await page.getByRole('button', { name: 'Search', exact: true }).click()
  await page.getByRole('button', { name: 'Credit ledger for ' + customerName }).click()
  await page.getByRole('button', { name: 'Receive payment #' + credit.id, exact: true }).click()
  const panel = page.getByRole('region', { name: 'Invoice payment' })
  await panel.getByLabel('Cash received (INR)').fill('10')
  await panel.getByRole('checkbox', { name: 'Cash already received for this invoice.' }).check()
  const collectionPath = prefix + '/customers/' + customer.id + '/credit-invoices/' + credit.id + '/payments'
  const collectionPosted = page.waitForResponse(r => r.url().endsWith(collectionPath) && r.request().method() === 'POST')
  await panel.getByRole('button', { name: 'Record payment' }).click()
  const collection = await collectionPosted
  assert.equal(collection.status(), 200)
  assert.equal((await collection.json()).amount, 10)
  await page.getByText(/Payment #\d+ recorded/).waitFor()
  assert.equal((await get(creditPath + '?locationId=' + locationId)).outstanding, 0)
  assert.equal(await cash(), startingCash + 30)
  assert.equal(await trackedStock(), startingStock - 1)
  await noStock()
  console.log('PASS mixed credit checkout, partial credit return, collection and cash/stock reconciliation')

  // Exercise the real Owner language selector and persisted billing settings.
  await page.locator('.app-sidebar .nav-entry').filter({ hasText: 'Business Settings' }).click()
  await page.getByRole('tab', { name: 'General', exact: true }).click()
  const locales = [
    { code: 'en', direction: 'ltr', general: 'General', billing: 'Billing & Payments',
      language: 'Language', label: 'Default for new products', untracked: 'Without stock management' },
    { code: 'hi', direction: 'ltr', general: 'सामान्य', billing: 'बिलिंग और भुगतान',
      language: 'भाषा', label: 'नए उत्पादों के लिए डिफ़ॉल्ट', untracked: 'बिना स्टॉक प्रबंधन' },
    { code: 'ar', direction: 'rtl', general: 'عام', billing: 'الفوترة والمدفوعات',
      language: 'اللغة', label: 'الإعداد الافتراضي للمنتجات الجديدة', untracked: 'بدون إدارة المخزون' }
  ]
  let current = locales[0]
  for (const locale of locales) {
    await page.getByRole('tabpanel').getByRole('combobox', { name: current.language, exact: true }).selectOption(locale.code)
    await page.waitForFunction(({ code, direction }) =>
      document.documentElement.lang === code && document.documentElement.dir === direction, locale)
    await page.getByRole('tab', { name: locale.billing, exact: true }).click()
    const field = page.getByLabel(locale.label, { exact: true })
    await field.waitFor()
    assert.equal(await field.inputValue(), 'Untracked')
    assert.equal(await field.locator('option:checked').textContent(), locale.untracked)
    for (const width of [360, 768, 1366]) {
      await page.setViewportSize({ width, height: 780 })
      await field.waitFor()
      await page.evaluate(() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve))))
      assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth + 1),
        'Inventory settings overflow: ' + locale.code + ' at ' + width)
      await page.screenshot({ path: fileURLToPath(new URL('inventory-settings-' + locale.code + '-' + width + '.png', output)), fullPage: true })
    }
    await page.getByRole('tab', { name: locale.general, exact: true }).click()
    current = locale
  }
  await page.getByRole('tabpanel').getByRole('combobox', { name: current.language, exact: true }).selectOption('en')
  await page.waitForFunction(() => document.documentElement.lang === 'en' && document.documentElement.dir === 'ltr')
  assert.equal((await get(prefix + '/billing-settings')).defaultInventoryMode, 'Untracked')
  console.log('PASS real Owner inventory settings in English Hindi Arabic, RTL and three viewport widths')
  if (food) {
    // Linux CI proves authorization and safe renderer unavailability, not PDF rendering.
    for (const path of [
      prefix + '/cash-sales/business-receipts/' + mixed.id + '/pdf?locationId=' + locationId,
      prefix + '/cash-sales/business-receipts/' + exchange.replacementSaleId + '/pdf?locationId=' + locationId,
      prefix + '/credit-sales/business-invoices/' + credit.id + '/pdf?locationId=' + locationId
    ]) {
      const response = await context.request.get(base + '/api' + path)
      assert.equal(response.status(), 503)
      assert.match(await response.text(), /Windows report host/)
    }
    const raw = (await get(stockPath + '?search=SHOP-BROWSER-STOCK')).items
    assert.equal(raw.length, 1)
    assert.equal(raw[0].quantity, 10)
    await arrange(prefix + '/cash-register/' + register.session.id + '/close', 'post', {
      locationId, expectedCash: startingCash + 30, actualCash: startingCash + 30,
      requestKey: 'food-01-advanced-browser-close', reason: ''
    })
    console.log('PASS FOOD-01 advanced mixed hold, refund, exchange, credit collection, PDF route and closing')
  }
  assert.deepEqual(errors, [])
  console.log('PASS real isolated HTTPS/SQL browser: inherited nonstock creation, standalone/mixed checkout, mixed refund and cash/stock reconciliation')
  await context.close()
} finally {
  await browser.close()
}
