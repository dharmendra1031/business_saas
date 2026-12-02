// Actual HTTPS browser + isolated SQL only. Accounts/businesses are created by the
// platform provisioning API in Platform_customer_to_first_sale_shop_lifecycle_and_food_release_boundary.
// The second tenant is a real FOOD-01 business using the existing counter engine.
import assert from 'node:assert/strict'
import { mkdir } from 'node:fs/promises'
import { fileURLToPath } from 'node:url'
import { chromium } from 'playwright'

const base = 'https://127.0.0.1:5173'
const output = new URL('../qa-acceptance/', import.meta.url)
await mkdir(output, { recursive: true })
const browser = await chromium.launch({ headless: true, executablePath: process.env.RETAIL_QA_BROWSER })
const sessions = []
try {
  for (const fixture of [
    { email: 'sql-shop-kirana@example.test', business: 'QA Kirana', nonstock: false, key: 'kirana' },
    { email: 'sql-shop-snacks@example.test', business: 'QA Food & Snacks Shop', nonstock: true, key: 'food-snacks' }
  ]) {
    const context = await browser.newContext({ ignoreHTTPSErrors: true, viewport: { width: 1366, height: 780 } })
    const page = await context.newPage()
    const errors = []
    page.on('pageerror', error => errors.push(error.message))
    const get = async path => {
      const response = await context.request.get(base + '/api' + path)
      assert.equal(response.status(), 200, path)
      return response.json()
    }
    const responseFor = (path, method = 'POST') => page.waitForResponse(r =>
      r.url().endsWith('/api' + path) && r.request().method() === method)
    async function screenshot(name) {
      await page.screenshot({ path: fileURLToPath(new URL('shop-' + fixture.key + '-' + name + '.png', output)), fullPage: true })
    }
    await page.goto(base)
    await page.getByRole('heading', { name: 'Sign in' }).waitFor()
    await page.getByLabel('Email address').fill(fixture.email)
    await page.getByLabel('Password').fill('TestPassword123!')
    const login = responseFor('/auth/login')
    await page.getByRole('button', { name: /^Sign in/ }).click()
    assert.equal((await login).status(), 204)
    const businesses = await get('/businesses')
    assert.equal(businesses.length, 1)
    const business = businesses[0]
    assert.equal(business.name, fixture.business)
    assert.equal(business.roleCode, 'Owner')
    assert.equal(business.typeCode, fixture.nonstock ? 'RESTAURANT' : 'RETAIL')
    if (fixture.nonstock) assert.equal(business.businessSubtypeId, 101)
    sessions.push({ context, businessId: business.id })
    const prefix = '/businesses/' + business.id
    const dashboard = await get(prefix + '/dashboard')
    assert.equal(dashboard.business.retailWorkspace, true)
    assert.equal(dashboard.locations.length, 1)
    const locationId = dashboard.locations[0].id
    const account = await get('/auth/me')
    const nav = label => page.locator('.app-sidebar .nav-entry').filter({ hasText: label })
    const initial = await get(prefix + '/billing-settings')
    assert.equal(initial.defaultInventoryMode, fixture.nonstock ? 'Untracked' : 'StockManaged')
    assert.equal(initial.preventSellingBelowCost, true)
    // Exercise a real Owner-only setting write, preserving below-cost protection.
    await nav('Business Settings').click()
    await page.getByRole('tab', { name: 'Billing & Payments', exact: true }).click()
    assert.equal(await page.locator('#billing-inventory-mode').inputValue(), initial.defaultInventoryMode)
    await page.locator('#allowProductPriceEditing').setChecked(!initial.allowProductPriceEditing)
    await page.locator('#billing-change-reason').fill('Browser shop lifecycle owner settings')
    const settingWrite = responseFor(prefix + '/billing-settings', 'PUT')
    await page.getByRole('form', { name: 'Billing & Payments settings' }).locator('button[type=submit]').click()
    assert.equal((await settingWrite).status(), 200)
    const saved = await get(prefix + '/billing-settings')
    assert.equal(saved.revision, initial.revision + 1)
    assert.equal(saved.allowProductPriceEditing, !initial.allowProductPriceEditing)
    assert.equal(saved.defaultInventoryMode, initial.defaultInventoryMode)
    await screenshot('settings')

    async function addProduct(name, sku, price, mode, cost) {
      await page.locator('.app-sidebar').getByRole('button', { name: 'Products', exact: true }).click()
      await page.getByRole('button', { name: 'Add Product' }).click()
      await page.locator('#product-name').fill(name)
      await page.locator('#product-sku').fill(sku)
      await page.locator('#product-price').fill(price === 0 ? '' : String(price))
      await page.locator('#product-inventory-mode').selectOption(mode)
      if (cost !== undefined) await page.locator('#product-configured-cost').fill(String(cost))
      const pending = responseFor(prefix + '/products')
      await page.getByRole('button', { name: 'Save product', exact: true }).click()
      const response = await pending
      assert.equal(response.status(), 201)
      const product = await response.json()
      const detail = await get(prefix + '/products/' + product.id)
      assert.equal(detail.inventoryMode, mode)
      assert.equal(detail.salePrice, price)
      if (cost !== undefined) assert.equal(detail.untrackedUnitCost, cost)
      await page.locator('#product-name').waitFor({ state: 'hidden' })
      return product.id
    }
    const purchasedName = fixture.nonstock ? 'Browser Cooking Oil' : 'Browser Rice Pack'
    const purchasedSku = 'SHOP-BROWSER-STOCK'
    const purchasedId = await addProduct(purchasedName, purchasedSku, fixture.nonstock ? 0 : 50, 'StockManaged')
    const saleName = fixture.nonstock ? 'Browser Samosa' : purchasedName
    const saleSku = fixture.nonstock ? 'SHOP-BROWSER-SAMOSA' : purchasedSku
    const saleId = fixture.nonstock ? await addProduct(saleName, saleSku, 15, 'Untracked', 8) : purchasedId
    await screenshot('products')
    await nav('Purchase Orders').click()
    await page.getByRole('button', { name: /^New Purchase(?: Order)?$/ }).click()
    if (await page.locator('#purchase-location').count()) {
      await page.locator('#purchase-location').click()
      await page.locator('#purchase-location-search-option-' + locationId).click()
    }
    await page.getByRole('button', { name: '+ New supplier', exact: true }).click()
    await page.locator('#new-supplier-name').fill('Browser Shop Supplier')
    await page.locator('#new-supplier-email').fill('browser-shop-supplier@example.test')
    const supplierWrite = responseFor(prefix + '/suppliers')
    await page.getByRole('button', { name: 'Save supplier', exact: true }).click()
    const supplierResponse = await supplierWrite
    assert.equal(supplierResponse.status(), 201)
    const supplier = await supplierResponse.json()
    await page.locator('#new-supplier-name').waitFor({ state: 'hidden' })
    await page.getByLabel('Item code or name').fill(purchasedSku)
    await page.getByLabel('Item code or name').press('Enter')
    await page.getByLabel(purchasedName + ' quantity').fill('10')
    await page.getByLabel(purchasedName + ' unit cost').fill('30')
    const purchaseWrite = responseFor(prefix + '/purchase-orders')
    await page.getByRole('button', { name: 'Save Purchase', exact: true }).click()
    const purchaseResponse = await purchaseWrite
    assert.equal(purchaseResponse.status(), 201)
    const purchase = await purchaseResponse.json()
    const purchasePath = prefix + '/purchase-orders/' + purchase.id
    await page.getByRole('button', { name: 'Receive goods', exact: true }).waitFor()
    const approved = await get(purchasePath)
    assert.equal(approved.status, 'Approved')
    assert.equal(approved.supplierId, supplier.id)
    assert.equal(approved.lines[0].productId, purchasedId)
    await page.getByRole('button', { name: 'Receive goods', exact: true }).click()
    await page.getByRole('button', { name: 'Receive all remaining' }).click()
    const posting = page.waitForResponse(r => r.url().includes('/api' + purchasePath + '/receivings/') &&
      r.url().endsWith('/post') && r.request().method() === 'POST')
    await page.getByRole('button', { name: 'Confirm & Update Stock' }).click()
    assert.equal((await posting).status(), 200)
    await page.getByText(/posted\. Stock and remaining PO quantity updated\./).waitFor()
    const received = await get(purchasePath)
    assert.equal(received.lines[0].receivedQuantity, 10)
    assert.equal(received.lines[0].remainingQuantity, 0)
    const stockPath = prefix + '/stock/locations/' + locationId
    const stock = async () => {
      const items = (await get(stockPath + '?search=' + purchasedSku)).items
      assert.equal(items.length, 1)
      return items[0].quantity
    }
    assert.equal(await stock(), 10)
    await screenshot('receiving')

    await page.locator('.app-sidebar').getByRole('button', { name: 'Open POS Checkout', exact: true }).click()
    await page.getByRole('region', { name: 'Point of Sale checkout' }).waitFor()
    const register = page.getByRole('region', { name: 'Cash register' })
    await register.getByLabel('Opening cash (INR)').fill('100')
    const opening = responseFor(prefix + '/cash-register/open')
    await register.getByRole('button', { name: 'Open Shift' }).click()
    const opened = await opening
    assert.equal(opened.status(), 200)
    const shift = await opened.json()
    assert.equal(shift.locationId, locationId)
    await register.getByText('Shift #' + shift.id + ' open · Opening cash INR 100.00').waitFor()
    await page.getByLabel('Search product or scan barcode').fill(saleSku)
    await page.getByRole('button', { name: 'Add exact barcode or SKU' }).click()
    await page.getByRole('spinbutton', { name: 'Quantity of ' + saleName }).fill('2')
    const total = fixture.nonstock ? 30 : 100
    await page.getByRole('button', { name: /Pay \/ Checkout/ }).click()
    await page.getByRole('dialog', { name: 'Complete Payment' }).waitFor()
    await page.getByLabel('Cash received').fill(String(total))
    const billing = responseFor(prefix + '/cash-sales')
    await page.getByRole('button', { name: 'Save Only' }).click()
    const billed = await billing
    assert.equal(billed.status(), 200)
    const receipt = await billed.json()
    assert.equal(receipt.total, total)
    assert.equal(receipt.lines[0].productId, saleId)
    assert.equal(receipt.lines[0].inventoryMode, fixture.nonstock ? 'Untracked' : 'StockManaged')
    await page.getByRole('button', { name: 'New sale' }).waitFor()
    assert.equal(await stock(), fixture.nonstock ? 10 : 8)
    if (fixture.nonstock) assert.equal((await get(stockPath + '?search=' + saleSku)).items.length, 0)
    await screenshot('receipt')
    const summary = await get(prefix + '/cash-register/' + shift.id + '/summary?locationId=' + locationId)
    assert.equal(summary.expectedCash, 100 + total)
    await page.getByRole('button', { name: 'New sale' }).click()
    await page.getByRole('button', { name: 'Exit POS' }).click()
    await nav('Reports').click()
    await page.getByRole('tab', { name: 'Day Closing' }).click()
    const shiftRow = page.getByRole('row').filter({ hasText: '#' + shift.id + ' / #' + account.id })
    await shiftRow.getByRole('button', { name: 'Review shift' }).click()
    await page.getByLabel('Actual counted cash').fill(String(100 + total))
    await page.getByRole('checkbox', { name: /I counted this shift/ }).check()
    const closing = responseFor(prefix + '/cash-register/' + shift.id + '/close')
    await page.getByRole('button', { name: 'Close shift', exact: true }).click()
    const closed = await closing
    assert.equal(closed.status(), 200)
    assert.equal((await closed.json()).variance, 0)
    await page.getByText('Shift #' + shift.id + ' closed successfully.').waitFor()
    await screenshot('closing')
    assert.deepEqual(errors, [])
    console.log('PASS admin-provisioned ' + fixture.key + ' real Owner settings, products, inline supplier, purchase, receive, POS, cash closing')
  }
  assert.equal(sessions.length, 2)
  for (const [index, session] of sessions.entries()) {
    const denied = await session.context.request.get(base + '/api/businesses/' + sessions[1 - index].businessId + '/dashboard')
    assert.equal(denied.status(), 404)
  }
  console.log('PASS shop lifecycle browser tenant isolation')
} finally {
  await browser.close()
}
