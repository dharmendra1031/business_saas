import assert from 'node:assert/strict'
import { mkdir } from 'node:fs/promises'
import { resolve } from 'node:path'
import { fileURLToPath } from 'node:url'
import { chromium } from 'playwright'

const base = process.env.BUSINESS_SAAS_QA_URL || 'http://127.0.0.1:5173'
const output = process.env.BUSINESS_SAAS_QA_OUTPUT ||
  fileURLToPath(new URL('../qa-artifacts/', import.meta.url))
await mkdir(output, { recursive: true })

const business = role => ({
  id: 1, name: 'Sample Retail', typeCode: 'RETAIL', typeName: 'Retail',
  countryCode: 'IN', currencyCode: 'INR', timeZoneId: 'Asia/Kolkata', roleCode: role
})
const dashboard = (role, hasProducts = false, pendingApprovals = 0, selectedBusinessId = 1, locationCount = 1, cashSalesFixture = false, stockAlertsFixture = false, ownerPos = false) => ({
  business: {
    id: selectedBusinessId, name: selectedBusinessId === 2 ? 'Second Retail' : 'Sample Retail', typeCode: 'RETAIL', typeName: 'Retail',
    countryCode: 'IN', currencyCode: 'INR', timeZoneId: 'Asia/Kolkata'
  },
  roleCode: role, locations: [
    { id: 1, name: 'Main Shop', code: 'MAIN' },
    ...(locationCount > 1 ? [{ id: 2, name: 'Second Location', code: 'SECOND' }] : [])
  ],
  subscription: { planCode: 'STARTER', status: 'Trial',
    trialEndsAtUtc: new Date(Date.now() + 14 * 24 * 60 * 60 * 1000).toISOString(),
    paidStartsAtUtc: null, paidEndsAtUtc: null, paidPlanVersionId: null },
  accessStatus: 'Trial', canOperate: true,
  hasProducts, pendingApprovals, cashSaleEnabled: role === 'Cashier' || ownerPos,
  stockAlerts: stockAlertsFixture && role === 'Owner' ? {
    count: 2, outOfStockCount: 1,
    items: [
      { productId: 11, productName: 'Blue Shirt', sku: 'BLUE-11',
        locationId: 1, locationName: 'Main Shop', quantity: 0, reorderLevel: 4 },
      { productId: 12, productName: 'Red Bag', sku: 'BAG-12',
        locationId: 2, locationName: 'Second Location', quantity: 2, reorderLevel: 3 }
    ]
  } : null,
  cashSalesToday: cashSalesFixture && role === 'Owner' ? {
    total: 150.25, billCount: 2, businessDate: '2026-11-22',
    recentReceipts: [
      { id: 41, locationId: 1, total: 150.25, postedAtUtc: '2026-11-22T12:00:00Z' }
    ]
  } : null
})
const overview = {
  totalCustomers: 0, totalBusinesses: 0, activeSubscriptions: 0, activeTrials: 0,
  expiredTrials: 0, businessGrowth: [], businessesByPlan: [], unassignedBusinesses: 0,
  expiringTrialCount: 0, expiringTrials: [], expiredPaidCount: 0, expiringPaidCount: 0, expiringPaid: [], recentActivity: []
}

function response(route, status, data) {
  return route.fulfill({
    status,
    ...(status === 204 ? { body: '' } : { contentType: 'application/json', body: JSON.stringify(data) })
  })
}

const browser = await chromium.launch({ headless: true, executablePath: process.env.BUSINESS_SAAS_QA_BROWSER })

async function scenario(name, {
  width = 1366, height = 768, role = 'Owner', initialFailure = false,
  businessFailure = false, multiple = false, challenge = false, verified = true,
  badPassword = false, lockedPassword = false, badMfa = false, hasProducts = false, pendingApprovals = 0,
  locationCount = 1, productsFixture = false, cashSalesFixture = false, stockAlertsFixture = false, ownerPos = false, globalCatalogueEnabled = false
} = {}) {
  const context = await browser.newContext({ viewport: { width, height }, deviceScaleFactor: 1 })
  const page = await context.newPage()
  const errors = []
  page.on('pageerror', error => errors.push(error.message))
  const state = { authenticated: false, initialFailure, businessFailure, challengePending: false,
    badPassword, lockedPassword, badMfa, lastMfaRequest: null }
  let businessRequests = 0
  const stockPaths = []
  const stockQueries = []

  await page.route('**/api/**', route => {
    const path = new URL(route.request().url()).pathname.replace(/^\/api/, '')
    if (path === '/businesses/1/cash-sales/pricing') return response(route, 200, {
      pricingRevision: 0, allowProductPriceEditing: false, enableDiscount: false, requiresQuote: false
    })
    if (path === '/auth/me') {
      if (state.initialFailure) return response(route, 503, { message: 'Temporary authentication service outage' })
      if (!state.authenticated) return response(route, 401, { message: 'Unauthenticated' })
      return response(route, 200, {
        id: 10, email: 'qa@example.test',
        isPlatformOwner: role === 'Platform', mfaVerified: role === 'Platform' && verified, globalCatalogueEnabled
      })
    }
    if (path === '/auth/options') return response(route, 200, { canRegister: false })
    if (path === '/auth/csrf') return response(route, 200, { token: 'qa-test-csrf' })
    if (path === '/auth/login') {
      if (state.badPassword) {
        state.badPassword = false
        return response(route, 401, { message: 'Unauthorized' })
      }
      if (state.lockedPassword) {
        state.lockedPassword = false
        return response(route, 429, { detail: 'Account temporarily locked. Try again later.' })
      }
      if (challenge) {
        state.challengePending = true
        return response(route, 200, { requiresTwoFactor: true })
      }
      state.authenticated = true
      return response(route, 204)
    }
    if (path === '/auth/logout') {
      state.authenticated = false
      return response(route, 204)
    }
    if (path === '/auth/mfa/verify') {
      assert.ok(state.challengePending, 'MFA must follow the password challenge')
      state.lastMfaRequest = route.request().postDataJSON()
      if (state.badMfa) {
        state.badMfa = false
        return response(route, 401, { message: 'Invalid verification code' })
      }
      state.authenticated = true
      state.challengePending = false
      return response(route, 204)
    }
    if (path === '/auth/mfa/status') return response(route, 200, { enabled: false, verified: false })
    if (path === '/businesses') {
      businessRequests++
      if (state.businessFailure) {
        state.businessFailure = false
        return response(route, 503, { message: 'Temporary business service outage' })
      }
      const first = business(role)
      return response(route, 200, multiple ? [first, { ...first, id: 2, name: 'Second Retail' }] : [first])
    }
    if (/^\/businesses\/\d+\/dashboard$/.test(path)) return response(route, 200, dashboard(role, hasProducts, pendingApprovals, Number(path.split('/')[2]), locationCount, cashSalesFixture, stockAlertsFixture, ownerPos))
    if (/^\/businesses\/\d+\/purchase-price-history$/.test(path))
      return response(route, 200, { products: [], items: [], hasMore: false })
    if (/^\/businesses\/\d+\/purchase-orders$/.test(path) && route.request().method() === 'GET')
      return response(route, 200, { items: [], total: 0, page: 1, pageSize: 20 })
    if (/^\/businesses\/\d+\/suppliers$/.test(path) && route.request().method() === 'GET')
      return response(route, 200, {
        items: [{ id: 21, name: 'Wholesaler', phone: '1234567890', email: '', isActive: true }],
        total: 1, page: 1, pageSize: 20
      })
    if (/^\/businesses\/\d+\/stock\/locations\/\d+\/movements$/.test(path)) {
      if (!stockAlertsFixture) return response(route, 200, { items: [], total: 0, page: 1, pageSize: 20 })
      const now = '2026-11-23T02:00:00Z'
      const items = [
        { id: 5, productId: 11, name: 'Blue Shirt', sku: 'BLUE-11',
          quantityChange: -4, balanceAfter: 0, sourceType: 'CashSaleLine',
          sourceId: 89, reason: null, postedAtUtc: now, actor: 'cashier@example.test' },
        { id: 4, productId: 11, name: 'Blue Shirt', sku: 'BLUE-11',
          quantityChange: 4, balanceAfter: 4, sourceType: 'Receiving',
          sourceId: 77, reason: null, postedAtUtc: now, actor: 'owner@example.test' }
      ]
      return response(route, 200, { items, total: items.length, page: 1, pageSize: 20 })
    }
    if (/^\/businesses\/\d+\/stock\/locations\/\d+$/.test(path)) {
      stockPaths.push(path)
      const url = new URL(route.request().url())
      stockQueries.push(path + url.search)
      if (stockAlertsFixture) {
        const locationId = Number(path.split('/').at(-1))
        const items = locationId === 1
          ? [
              { id: 11, name: 'Blue Shirt', sku: 'BLUE-11', isActive: true,
                quantity: 0, hasStockRecord: true, reorderLevel: 4 },
              { id: 13, name: 'Fine Notebook', sku: 'NOTE-13', isActive: true,
                quantity: 20, hasStockRecord: true, reorderLevel: 5 }
            ]
          : [{ id: 12, name: 'Red Bag', sku: 'BAG-12', isActive: true,
              quantity: 2, hasStockRecord: true, reorderLevel: 3 }]
        const filtered = url.searchParams.get('alertsOnly') === 'true'
          ? items.filter(item => item.reorderLevel !== null && item.quantity <= item.reorderLevel)
          : items
        return response(route, 200, { items: filtered, total: filtered.length, page: 1, pageSize: 20 })
      }
      return response(route, 200, { items: [], total: 0, page: 1, pageSize: 20 })
    }
    if (productsFixture && /^\/businesses\/\d+\/products\/options$/.test(path))
      return response(route, 200, {
        categories: [{ id: 1, name: 'General', parentId: null, isActive: true },
          { id: 2, name: 'Clothing', parentId: null, isActive: true }],
        units: [{ id: 1, name: 'Item', code: 'ITEM' }]
      })
    if (productsFixture && /^\/businesses\/\d+\/products$/.test(path)) {
      const params = new URL(route.request().url()).searchParams
      let items = [
        { id: 11, name: 'Blue Shirt', sku: 'BLUE-11', barcode: '100001', categoryId: 2,
          categoryName: 'Clothing', unitId: 1, unitCode: 'ITEM', salePrice: 450,
          taxClassification: '', reorderLevel: 4, isActive: true },
        { id: 12, name: 'Red Bag', sku: 'BAG-12', barcode: null, categoryId: 1,
          categoryName: 'General', unitId: 1, unitCode: 'ITEM', salePrice: 220,
          taxClassification: '', reorderLevel: null, isActive: false }
      ]
      if (params.has('locationId') && params.get('search') === 'Catalog page') {
        const page = Number(params.get('page') || 1)
        const catalog = Array.from({ length: 21 }, (_, index) => ({
          id: 200 + index, name: 'Catalog page item ' + (index + 1), sku: 'CAT-' + (index + 1),
          unitCode: 'ITEM', isActive: true, availableStock: index
        }))
        return response(route, 200, { items: catalog.slice((page - 1) * 20, page * 20),
          total: catalog.length, page, pageSize: 20 })
      }
      const code = params.get('code')
      if (code) items = items.filter(item => item.sku === code.toUpperCase())
      if (params.has('locationId')) items = items.map(item => ({ ...item, availableStock: 0 }))
      const term = (params.get('search') ?? '').toLowerCase()
      if (term) items = items.filter(item =>
        item.name.toLowerCase().includes(term) || item.sku.toLowerCase().includes(term) ||
        item.barcode?.includes(term))
      const status = params.get('status')
      if (status === 'active') items = items.filter(item => item.isActive)
      if (status === 'inactive') items = items.filter(item => !item.isActive)
      const category = Number(params.get('categoryId') || 0)
      if (category > 0) items = items.filter(item => item.categoryId === category)
      return response(route, 200, { items, total: items.length, page: 1, pageSize: 20 })
    }
    if (/^\/businesses\/\d+\/cash-sales\/products$/.test(path)) return response(route, 200, [])
    if (path === '/platform/overview') return response(route, 200, overview)
    if (path === '/platform/businesses') return response(route, 200, { items: [], total: 0 })
    if (path === '/platform/plans') return response(route, 200, [])
    if (path === '/platform/access') return response(route, 200, { canViewBusinesses: role === 'Platform' })
    return response(route, 404, { message: 'Not part of this isolated browser fixture' })
  })
  await page.goto(base, { waitUntil: 'domcontentloaded' })

  async function screenshot(file) {
    await page.screenshot({ path: resolve(output, file + '.png'), fullPage: true })
  }
  async function check() {
    assert.deepEqual(errors, [], name + ': uncaught browser errors')
  }
  async function login(viaKeyboard = false) {
    await page.getByRole('heading', { name: 'Sign in' }).waitFor()
    await page.getByLabel('Email address').fill('qa@example.test')
    await page.getByLabel('Password').fill('TestPassword!234')
    if (viaKeyboard) await page.getByLabel('Password').press('Enter')
    else await page.getByRole('button', { name: /^Sign in/ }).click()
  }
  return { page, context, state, screenshot, check, login, get businessRequests() { return businessRequests }, stockPaths, stockQueries }
}

try {
  {
    const context = await browser.newContext({ viewport: { width: 360, height: 780 } })
    const page = await context.newPage()
    const errors = []
    const invitationRequests = []
    page.on('pageerror', error => errors.push(error.message))
    await page.route('**/api/**', route => {
      const path = new URL(route.request().url()).pathname
      if (path.includes('owner-invitations')) invitationRequests.push(path)
      if (path === '/api/auth/options') return response(route, 200, { canRegister: false })
      if (path === '/api/auth/me') return response(route, 401, {})
      if (path === '/api/public/platform-availability') return response(route, 200, { serverTimeUtc: new Date().toISOString(), maintenance: null, announcements: [] })
      return response(route, 404, {})
    })
    await page.goto(base + '/?invite=' + 'A'.repeat(43))
    await page.getByRole('heading', { name: 'Sign in' }).waitFor()
    assert.equal(new URL(page.url()).search, '')
    assert.deepEqual(invitationRequests, [])
    assert.deepEqual(errors, [])
    await context.close()
    console.log('PASS obsolete Owner invitation links return to sign-in without invitation API calls')
  }
  for (const viewport of [
    { name: '1536-desktop', width: 1536, height: 864 },
    { name: '1366-desktop', width: 1366, height: 768 },
    { name: '768-tablet', width: 768, height: 1024 },
    { name: '360-mobile', width: 360, height: 780 }
  ]) {
    const t = await scenario(viewport.name, viewport)
    await t.page.getByRole('heading', { name: 'Sign in' }).waitFor()
    await t.page.locator('#email').focus()
    await t.page.keyboard.press('Tab')
    assert.equal(await t.page.evaluate(() => document.activeElement?.id), 'password',
      viewport.name + ': Tab should focus password')
    await t.page.keyboard.press('Tab')
    assert.equal(await t.page.evaluate(() => document.activeElement?.getAttribute('type')), 'submit',
      viewport.name + ': Tab should focus Sign in')
    const width = await t.page.evaluate(() => document.documentElement.scrollWidth)
    assert.ok(width <= viewport.width + 1, viewport.name + ': horizontal overflow ' + width)
    assert.equal(await t.page.evaluate(() =>
      getComputedStyle(document.documentElement).getPropertyValue('--ink').trim()),
      '#000000', 'Light-screen text uses near-black instead of pale blue')
    await t.screenshot('login-' + viewport.name)
    await t.check()
    await t.context.close()
    console.log('PASS responsive login', viewport.name)
  }

  {
    const t = await scenario('initial-outage', { initialFailure: true })
    await t.page.getByRole('heading', { name: 'Unable to load your session' }).waitFor()
    await t.screenshot('initial-session-outage')
    t.state.initialFailure = false
    await t.page.getByRole('button', { name: 'Retry connection' }).click()
    await t.page.getByRole('heading', { name: 'Sign in' }).waitFor()
    await t.check()
    await t.context.close()
    console.log('PASS session outage / retry / unauthenticated')
  }

  {
    const t = await scenario('business-outage', { businessFailure: true })
    await t.login()
    await t.page.getByRole('heading', { name: 'Unable to load businesses' }).waitFor()
    assert.equal(await t.page.getByText('Temporary business service outage').count(), 1)
    await t.screenshot('assigned-business-outage')
    await t.page.getByRole('button', { name: 'Retry loading businesses' }).click()
    await t.page.getByRole('heading', { name: 'Business Dashboard', exact: true }).waitFor()
    await t.check()
    await t.context.close()
    console.log('PASS authenticated business outage / retry / direct workspace')
  }


  {
    // A delayed business list must not restore the picker after explicit sign-out.
    const t = await scenario('stale-businesses-after-logout', { multiple: true })
    let unblock
    const blocked = new Promise(resolve => { unblock = resolve })
    let received
    const requestReceived = new Promise(resolve => { received = resolve })
    let delivered
    const responseDelivered = new Promise(resolve => { delivered = resolve })
    await t.page.route('**/api/businesses', async route => {
      received()
      await blocked
      await response(route, 200, [business('Owner')])
      delivered()
    })
    await t.login()
    await requestReceived
    await t.page.getByRole('button', { name: 'Sign out' }).click()
    await t.page.getByRole('heading', { name: 'Sign in' }).waitFor()
    unblock()
    await responseDelivered
    await t.page.waitForTimeout(100)
    assert.equal(await t.page.getByRole('heading', { name: 'Sign in' }).count(), 1,
      'An old business-list response cannot replace the sign-in page')
    await t.check()
    await t.context.close()
    console.log('PASS AUTH stale business list ignored after sign-out')
  }

  for (const staleStatus of [200, 401]) {
    const t = await scenario('stale-dashboard-' + staleStatus, { multiple: true })
    await t.login()
    await t.page.getByRole('heading', { name: 'Choose a business' }).waitFor()
    let unblock
    const blocked = new Promise(resolve => { unblock = resolve })
    let received
    const requestReceived = new Promise(resolve => { received = resolve })
    let delivered
    const responseDelivered = new Promise(resolve => { delivered = resolve })
    await t.page.route('**/api/businesses/1/dashboard', async route => {
      received()
      await blocked
      await response(route, staleStatus,
        staleStatus === 200 ? dashboard('Owner') : { message: 'Old session expired' })
      delivered()
    })
    await t.page.getByRole('button', { name: 'Open Sample Retail as Owner' }).click()
    await requestReceived
    await t.page.getByRole('button', { name: 'Sign out' }).click()
    await t.page.getByRole('heading', { name: 'Sign in' }).waitFor()
    if (staleStatus === 401) {
      await t.login()
      await t.page.getByRole('heading', { name: 'Choose a business' }).waitFor()
    }
    unblock()
    await responseDelivered
    await t.page.waitForTimeout(100)
    if (staleStatus === 200) {
      assert.equal(await t.page.getByRole('heading', { name: 'Sign in' }).count(), 1,
        'An old dashboard response cannot restore the logged-out workspace')
    } else {
      assert.equal(await t.page.getByRole('heading', { name: 'Choose a business' }).count(), 1,
        'An old 401 must not log out the newly authenticated session')
    }
    await t.check()
    await t.context.close()
    console.log('PASS AUTH stale dashboard ' + staleStatus + ' ignored after auth transition')
  }

  {
    const t = await scenario('business-owner', { role: 'Owner' })
    await t.login(true)
    await t.page.getByRole('heading', { name: 'Business Dashboard', exact: true }).waitFor()
    await t.page.getByRole('heading', { name: 'Complete store setup' }).waitFor()
    const ownerText = await t.page.evaluate(() => ({
      heading: getComputedStyle(document.querySelector('.business-shell .business-setup-panel h2')).color,
      nav: getComputedStyle(document.querySelector('.business-shell .app-sidebar .nav-entry')).color
    }))
    assert.equal(ownerText.heading, 'rgb(0, 0, 0)', 'Light workspace headings are near-black')
    assert.equal(ownerText.nav, 'rgb(255, 255, 255)', 'Dark navigation text is pure white')
    assert.equal(await t.page.locator('.business-dashboard-summary').count(), 0, 'Active owner must not show redundant subscription summary')
    const dashboardTop = await t.page.getByRole('region', { name: 'Complete store setup' }).boundingBox()
    assert.ok(dashboardTop && dashboardTop.y < 200, 'Store setup must begin near the top')
    assert.equal(await t.page.locator('.business-action-card').count(), 0, 'No duplicated navigation cards')
    await t.page.getByRole('heading', { name: 'Complete store setup' }).waitFor()
    assert.equal(await t.page.locator('.business-kpi-card').count(), 0, 'New businesses must not show empty KPI tiles')
    assert.equal(await t.page.getByRole('heading', { name: 'Business Dashboard', exact: true }).count(), 1)
    assert.equal(await t.page.getByText('No plan', { exact: false }).count(), 0,
      'Trial fixture must show an actual plan rather than conflicting No plan status')
    assert.equal(await t.page.getByText('Welcome to Sample Retail').count(), 0)
    assert.equal(await t.page.getByText('Switch Business').count(), 0, 'No single-business switch')
    await t.screenshot('owner-workspace')
    await t.check()
    await t.context.close()
    console.log('PASS owner automatic destination')
  }


  {
    const t = await scenario('business-owner-mobile', { role: 'Owner', width: 360, height: 780 })
    await t.login()
    await t.page.getByRole('heading', { name: 'Business Dashboard', exact: true }).waitFor()
    const width = await t.page.evaluate(() => document.documentElement.scrollWidth)
    assert.ok(width <= 361, 'Business dashboard must not overflow 360px mobile')
    assert.equal(await t.page.locator('.business-dashboard-summary').count(), 0, 'Active owner must not show redundant subscription summary')
    const setupPanel = await t.page.getByRole('region', { name: 'Complete store setup' }).boundingBox()
    assert.ok(setupPanel && setupPanel.y < 210, 'Mobile setup must be visible without a large hero')
    assert.equal(await t.page.locator('.business-action-card').count(), 0, 'No duplicate menu cards')
    assert.equal(await t.page.locator('.business-kpi-card').count(), 0, 'Mobile new-store view must not show KPI tiles')
    for (const [language, previous, heading, addProduct, direction] of [
      ['hi', 'Language', 'स्टोर सेटअप पूरा करें', 'पहला उत्पाद जोड़ें', 'ltr'],
      ['ar', 'भाषा', 'أكمل إعداد المتجر', 'أضف منتجك الأول', 'rtl']
    ]) {
      await t.page.getByRole('combobox', { name: previous, exact: true }).selectOption(language)
      await t.page.getByRole('heading', { name: heading, exact: true }).waitFor()
      await t.page.getByRole('button', { name: addProduct, exact: true }).waitFor()
      await t.page.waitForFunction(d => document.documentElement.dir === d, direction)
      assert.ok(await t.page.evaluate(() => document.documentElement.scrollWidth <= 361))
      await t.screenshot('BUS-01-owner-setup-' + language + '-360')
    }
    await t.page.getByRole('combobox', { name: 'اللغة', exact: true }).selectOption('en')
    await t.page.getByRole('heading', { name: 'Complete store setup', exact: true }).waitFor()
    await t.screenshot('BUS-01-owner-dashboard-mobile-360')
    await t.check()
    await t.context.close()
    console.log('PASS BUS-01 compact business dashboard at 360px')
  }

  {
    const t = await scenario('owner-operational', { role: 'Owner', hasProducts: true, pendingApprovals: 3 })
    await t.login()
    await t.page.getByRole('heading', { name: 'Business Dashboard', exact: true }).waitFor()
    assert.equal(await t.page.locator('.business-kpi-card').count(), 0,
      'Approvals should appear only as an action, not as a duplicate KPI')
    await t.page.getByRole('button', { name: /Review 3 draft purchase orders/ }).waitFor()
    await t.page.getByRole('heading', { name: 'Attention Needed' }).waitFor()
    assert.equal(await t.page.getByRole('heading', { name: 'Recent Activity' }).count(), 0,
      'An unsupported activity feed must not be an empty panel')
    assert.equal(await t.page.getByRole('heading', { name: 'Complete store setup' }).count(), 0)
    assert.equal(await t.page.locator('.business-action-card').count(), 0)
    const actions = t.page.getByRole('region', { name: 'Daily work' })
    assert.equal(await actions.getByRole('button').count(), 6)
    for (const width of [1366, 768, 360]) {
      await t.page.setViewportSize({ width, height: 820 })
      assert.ok(await t.page.evaluate(() => document.documentElement.scrollWidth) <= width + 1)
    }
    await t.page.setViewportSize({ width: 1366, height: 768 })
    await t.screenshot('BUS-01-owner-operational-desktop')
    await t.page.getByRole('button', { name: /Review 3 draft purchase orders/ }).click()
    await t.page.getByRole('heading', { name: 'Purchase Orders', level: 2 }).waitFor()
    await t.check()
    await t.context.close()
    console.log('PASS BUS-01 operational owner three sections and review action')
  }

  {
    const t = await scenario('purchase-catalog-on-demand', {
      role: 'Owner', hasProducts: true, pendingApprovals: 2, productsFixture: true
    })
    const catalogReads = []
    t.page.on('request', request => {
      const url = new URL(request.url())
      if (/^\/api\/businesses\/1\/(suppliers|products)$/.test(url.pathname)) {
        catalogReads.push(url.pathname)
        if (request.method() === 'GET' && url.pathname.endsWith('/suppliers'))
          assert.equal(url.searchParams.get('activeOnly'), 'true', 'Supplier filtering must occur before server pagination')
      }
    })
    await t.login()
    await t.page.getByRole('button', { name: /Review 2 draft purchase orders/ }).click()
    await t.page.getByRole('heading', { name: 'Purchase Orders', level: 2 }).waitFor()
    await t.page.getByText('No purchase orders yet.').waitFor()
    assert.equal(catalogReads.length, 0,
      'Reviewing purchase orders should not fetch supplier or product creation catalogs')

    await t.page.getByRole('button', { name: /^New Purchase(?: Order)?$/ }).click()
    await t.page.getByRole('heading', { name: /^New purchase(?: order)?$/, level: 3 }).waitFor()
    assert.equal(await t.page.getByRole('heading', { name: 'Purchase order list' }).count(), 0,
      'Order entry must not show the unrelated register')
    const purchaseLayout = () => t.page.evaluate(() => {
      const form = document.querySelector('.purchase-entry-table')?.closest('form')
      const bounds = form.getBoundingClientRect()
      return { x: bounds.x, y: bounds.y, width: bounds.width, height: bounds.height,
        scrollHeight: document.documentElement.scrollHeight }
    })
    const originalLayout = await purchaseLayout()
    await t.page.locator('#purchase-supplier').click()
    const supplierLookup = t.page.getByRole('dialog', { name: 'Search suppliers' })
    await supplierLookup.getByRole('button', { name: 'Wholesaler' }).waitFor()
    assert.equal(await supplierLookup.getByRole('button', { name: 'Next', exact: true }).count(), 0)
    assert.deepEqual(await purchaseLayout(), originalLayout, 'Supplier lookup must not shift the form or change page height')
    await t.page.keyboard.press('Escape')
    await t.page.getByRole('button', { name: 'Search items' }).click()
    const itemLookup = t.page.getByRole('dialog', { name: 'Search items' })
    await itemLookup.getByRole('button', { name: /Blue Shirt/ }).waitFor()
    await itemLookup.getByRole('columnheader', { name: 'Available stock' }).waitFor()
    assert.equal(await itemLookup.getByRole('row').filter({ hasText: 'Blue Shirt' }).locator('td').last().innerText(), '0')
    await itemLookup.getByText('Location: Main Shop').waitFor()
    const dialogHeight = (await itemLookup.boundingBox()).height
    await itemLookup.getByRole('searchbox').fill('does not exist')
    await itemLookup.getByText('No selectable items on this page').waitFor()
    assert.equal((await itemLookup.boundingBox()).height, dialogHeight, 'Search results must not resize the popup')
    await itemLookup.getByRole('searchbox').fill('Catalog page')
    await itemLookup.getByRole('button', { name: /Catalog page item 20 ·/ }).waitFor()
    await itemLookup.getByRole('button', { name: 'Next', exact: true }).click()
    await itemLookup.getByRole('button', { name: /Catalog page item 21 ·/ }).waitFor()
    assert.equal(await itemLookup.getByRole('button', { name: 'Next', exact: true }).isDisabled(), true)
    await itemLookup.getByRole('button', { name: 'Previous', exact: true }).click()
    await itemLookup.getByRole('button', { name: /Catalog page item 20 ·/ }).waitFor()
    await itemLookup.getByRole('searchbox').fill('')
    await itemLookup.getByRole('button', { name: /Blue Shirt/ }).waitFor()
    assert.deepEqual(await purchaseLayout(), originalLayout, 'Item lookup must not shift the form or change page height')
    await itemLookup.getByRole('searchbox').fill('Blue')
    await itemLookup.getByRole('button', { name: /Blue Shirt/ }).waitFor()
    await t.page.keyboard.press('Escape')
    await itemLookup.waitFor({ state: 'hidden' })
    assert.equal(await t.page.getByRole('dialog').count(), 0)
    assert.equal(await t.page.locator('select#purchase-supplier, select#purchase-product').count(), 0)
    assert.equal(await t.page.getByLabel('Find supplier').count(), 0)
    assert.equal(await t.page.getByLabel('Find product').count(), 0)
    assert.ok(catalogReads.some(path => path.endsWith('/suppliers')),
      'Supplier lookup should load when the draft form opens')
    assert.ok(catalogReads.some(path => path.endsWith('/products')),
      'Product lookup should load when the draft form opens')
    await t.page.getByRole('button', { name: '+ New supplier' }).click()
    const supplierForm = t.page.getByRole('dialog', { name: 'New supplier' })
    await supplierForm.waitFor()
    assert.deepEqual(await purchaseLayout(), originalLayout, 'New supplier must not resize the purchase form')
    assert.equal(await supplierForm.locator('#new-supplier-name').evaluate(el => el === document.activeElement), true)
    await supplierForm.locator('#new-supplier-name').fill('Not Saved')
    await supplierForm.locator('#new-supplier-phone').fill('1234567890')
    await t.page.keyboard.press('Escape')
    await supplierForm.waitFor({ state: 'hidden' })
    await t.page.getByRole('button', { name: '+ New supplier' }).click()
    assert.equal(await t.page.locator('#new-supplier-name').inputValue(), '',
      'Cancel adding supplier must discard the supplier draft')
    assert.equal(await t.page.locator('#new-supplier-phone').inputValue(), '')
    await supplierForm.getByRole('button', { name: 'Cancel adding supplier' }).click()
    await t.page.locator('#purchase-supplier').click()
    await t.page.locator('#purchase-supplier-search').fill('Wholesaler')
    await t.page.locator('#purchase-supplier-search-option-21').waitFor()
    await t.page.locator('#purchase-supplier-search').press('Enter')
    assert.match(await t.page.locator('#purchase-supplier').inputValue(), /Wholesaler/)
    assert.equal(await t.page.locator('.purchase-entry-table tbody #purchase-product').count(), 1,
      'Item lookup must be directly inside the next entry row')
    assert.equal(await t.page.locator('#purchase-location').count(), 0, 'Single location is selected automatically')
    await t.page.locator('#purchase-product').fill('BLUE-11')
    await t.page.locator('#purchase-product').press('Enter')
    await t.page.waitForFunction(() => document.activeElement?.id === 'purchase-qty-11')
    assert.equal(await t.page.getByRole('spinbutton', { name: 'Blue Shirt unit cost' }).inputValue(), '',
      'Rate must be entered intentionally, not silently defaulted to zero')
    assert.equal(await t.page.getByRole('button', { name: 'Save Purchase' }).isDisabled(), true)
    await t.page.getByRole('spinbutton', { name: 'Blue Shirt quantity' }).fill('4')
    await t.page.getByRole('spinbutton', { name: 'Blue Shirt unit cost' }).fill('25')
    await t.page.locator('.purchase-entry-table tbody tr').filter({ hasText: 'Blue Shirt' })
      .getByText(/100[.]00/).waitFor()
    await t.page.getByText(/Total:.*100[.]00/).waitFor()
    let supplierPosts = 0
    await t.page.route('**/api/businesses/1/suppliers', async route => {
      if (route.request().method() !== 'POST') return route.fallback()
      supplierPosts++
      assert.deepEqual(route.request().postDataJSON(), { name: 'New Trading', phone: '9876543210', email: '' })
      if (supplierPosts === 1) return response(route, 409, { message: 'Supplier name already exists.' })
      return response(route, 201, { id: 22, name: 'New Trading', phone: '9876543210', email: '', isActive: true })
    })
    await t.page.getByText('No purchase history', { exact: true }).waitFor()
    const filledLayout = await purchaseLayout()
    await t.page.getByRole('button', { name: '+ New supplier' }).click()
    await supplierForm.locator('#new-supplier-name').fill('New Trading')
    await supplierForm.locator('#new-supplier-phone').fill('9876543210')
    await supplierForm.getByRole('button', { name: 'Save supplier' }).click()
    await supplierForm.getByRole('alert').getByText('Supplier name already exists.').waitFor()
    assert.equal(await supplierForm.locator('#new-supplier-name').inputValue(), 'New Trading')
    assert.equal(await t.page.locator('#purchase-supplier').inputValue(), 'Wholesaler')
    assert.deepEqual(await purchaseLayout(), filledLayout, 'Supplier failure must not shift the underlying purchase')
    await supplierForm.getByRole('button', { name: 'Save supplier' }).click()
    await supplierForm.waitFor({ state: 'hidden' })
    assert.equal(await t.page.locator('#purchase-supplier').inputValue(), 'New Trading')
    assert.equal(await t.page.getByRole('spinbutton', { name: 'Blue Shirt quantity' }).inputValue(), '4')
    assert.equal(await t.page.getByRole('spinbutton', { name: 'Blue Shirt unit cost' }).inputValue(), '25')
    assert.equal(supplierPosts, 2)
    await t.page.getByText('No purchase history', { exact: true }).waitFor()
    assert.deepEqual(await purchaseLayout(), filledLayout, 'Supplier save must preserve the purchase layout')
    await t.screenshot('purchase-entry-compact-desktop')
    for (const width of [768, 360]) {
      await t.page.setViewportSize({ width, height: 900 })
      assert.ok(await t.page.evaluate(() => document.documentElement.scrollWidth) <= width + 1,
        'Purchase entry must not overflow the workspace')
      await t.screenshot('purchase-entry-compact-' + width)
      const beforePopup = await purchaseLayout()
      await t.page.getByRole('button', { name: '+ New supplier' }).click()
      await supplierForm.waitFor()
      const box = await supplierForm.boundingBox()
      assert.ok(box.x >= 0 && box.x + box.width <= width && box.y >= 0 && box.y + box.height <= 900,
        'New supplier dialog must remain inside viewport')
      assert.deepEqual(await purchaseLayout(), beforePopup, 'New supplier must not change layout on small screens')
      await t.screenshot('new-supplier-popup-' + width)
      await supplierForm.getByRole('button', { name: 'Cancel adding supplier' }).click()
      await supplierForm.waitFor({ state: 'hidden' })
    }
    await t.page.setViewportSize({ width: 1440, height: 900 })
    await t.page.getByRole('button', { name: 'Cancel', exact: true }).click()
    await t.page.getByRole('heading', { name: /^New purchase(?: order)?$/, level: 3 }).waitFor({ state: 'hidden' })
    await t.page.getByRole('button', { name: /^New Purchase(?: Order)?$/ }).click()
    await t.page.getByRole('heading', { name: /^New purchase(?: order)?$/, level: 3 }).waitFor()
    assert.equal(await t.page.locator('#purchase-supplier').inputValue(), '',
      'Canceled order must not keep the previous supplier')
    assert.equal(await t.page.getByRole('spinbutton', { name: 'Blue Shirt quantity' }).count(), 0,
      'Canceled order must not keep previously selected product lines')
    await t.page.getByRole('button', { name: 'Cancel', exact: true }).click()
    await t.check()
    await t.context.close()
    console.log('PASS Purchase catalogs load on demand; canceled drafts reopen empty')
  }


  {
    const t = await scenario('purchase-catalogue-and-private-adoption', {
      role: 'Owner', hasProducts: true, productsFixture: true, globalCatalogueEnabled: true
    })
    let adoptionCalls = 0
    let privateCalls = 0
    let readCalls = 0
    await t.page.route('**/api/businesses/1/global-products?*', route =>
      response(route, 200, { items: [{ id: 50, name: 'Catalogue Rice', barcode: null,
        brand: 'QA Brand', packSize: '1kg', unit: 'ITEM', revision: 1 }], nextAfterId: null }))
    await t.page.route('**/api/businesses/1/global-products/50/adopt', route => {
      adoptionCalls++
      assert.equal(route.request().postDataJSON().salePrice, 25)
      return response(route, 201, { id: 51 })
    })
    await t.page.route('**/api/businesses/1/products/51', route =>
      response(route, 200, { id: 51, name: 'Catalogue Rice', sku: 'AUTO-51', unitCode: 'ITEM', isActive: true }))
    await t.page.route('**/api/businesses/1/products', route => {
      if (route.request().method() !== 'POST') return route.fallback()
      privateCalls++
      assert.equal(route.request().postDataJSON().name, 'Private Rice')
      return response(route, 201, { id: 52 })
    })
    await t.page.route('**/api/businesses/1/products/52', route => {
      readCalls++
      return readCalls === 1 ? response(route, 503, { message: 'Refresh failed' }) :
        response(route, 200, { id: 52, name: 'Private Rice', sku: 'AUTO-52', unitCode: 'ITEM', isActive: true })
    })
    await t.login()
    await t.page.locator('.app-sidebar .nav-entry').filter({ hasText: 'Purchase Orders' }).click()
    await t.page.getByRole('button', { name: /^New Purchase(?: Order)?$/ }).click()
    await t.page.locator('#purchase-supplier').click()
    await t.page.locator('#purchase-supplier-search-option-21').click()
    await t.page.locator('#purchase-product').fill('BLUE-11')
    await t.page.locator('#purchase-product').press('Enter')
    await t.page.locator('#purchase-qty-11').fill('3')
    await t.page.getByRole('button', { name: 'Add from Global Catalogue' }).click()
    const picker = t.page.getByRole('dialog', { name: 'Global product catalogue' })
    await picker.getByLabel('Catalogue name or barcode').fill('Catalogue Rice')
    await picker.getByRole('button', { name: 'Search', exact: true }).click()
    await picker.getByRole('button', { name: /Catalogue Rice/ }).click()
    await picker.locator('#catalogue-price').fill('25')
    await picker.getByRole('button', { name: 'Add to My Products' }).click()
    await t.page.locator('#purchase-qty-51').waitFor()
    await t.page.getByRole('button', { name: 'New Private Product' }).click()
    const form = t.page.getByRole('dialog', { name: 'New private product' })
    await form.locator('#product-name').fill('Private Rice')
    await form.locator('#product-price').fill('30')
    await form.getByRole('button', { name: 'Save product' }).click()
    await form.getByRole('button', { name: 'Verify saved product' }).click()
    await t.page.locator('#purchase-qty-52').waitFor()
    assert.equal(adoptionCalls, 1)
    assert.equal(privateCalls, 1)
    assert.equal(readCalls, 2)
    assert.equal(await t.page.locator('#purchase-qty-11').inputValue(), '3')
    assert.equal(await t.page.locator('#purchase-supplier').inputValue(), 'Wholesaler')
    await t.check()
    await t.context.close()
    console.log('PASS catalogue and private adoption preserve purchase draft and verify saved product without repost')
  }

  for (const { retryPosting, converted } of [
    { retryPosting: false, converted: false },
    { retryPosting: true, converted: false },
    { retryPosting: false, converted: true }
  ]) {
    // The same UI path must work normally and after a draft was saved but posting failed.
    const t = await scenario(converted ? 'purchase-alternate-unit' : retryPosting ? 'purchase-post-recovery' : 'purchase-to-stock-browser-flow', {
      role: 'Owner', hasProducts: true, productsFixture: true
    })
    if (converted) await t.page.route('**/api/businesses/1/products?*', route =>
      response(route, 200, { items: [{ id: 11, name: 'Blue Shirt', sku: 'BLUE-11',
        unitCode: 'KG', isActive: true, conversions: [{ unitId: 32, unitCode: 'BOX', factor: 12.5, isActive: true }] }],
        total: 1, page: 1, pageSize: 20 }))
    const factor = converted ? 12.5 : 1
    let order = null
    let receiving = null
    let stock = 0
    let receivingPosts = 0
    let receivingCreates = 0
    let postingAttempts = 0
    await t.page.route('**/api/businesses/1/purchase-orders**', route => {
      const request = route.request()
      const path = new URL(request.url()).pathname
      const method = request.method()
      if (path.endsWith('/purchase-orders') && method === 'GET') {
        const params = new URL(request.url()).searchParams
        const visible = order && (!params.has('draftOnly') || order.status === 'Draft')
        return response(route, 200, {
          items: visible ? [{ id: order.id, locationId: 1, locationName: 'Main Shop',
            supplierId: 21, supplierName: 'Wholesaler', status: order.status,
            createdAtUtc: '2026-11-23T02:00:00Z' }] : [],
          total: visible ? 1 : 0, page: 1, pageSize: 20
        })
      }
      if (path.endsWith('/purchase-orders') && method === 'POST') {
        const body = request.postDataJSON()
        assert.equal(body.locationId, 1)
        assert.equal(body.supplierId, 21)
        assert.deepEqual(body.lines.map(({ productId, quantity, unitCost }) =>
          ({ productId, quantity, unitCost })), [{ productId: 11, quantity: 2, unitCost: 40 }])
        if (converted) {
          assert.equal(body.lines[0].unitId, 32)
          assert.equal(body.lines[0].expectedFactor, factor)
          assert.equal(body.lines[0].expectedBaseUnitCode, 'KG')
        }
        order = { id: 71, status: 'Draft', quantity: 2 }
        return response(route, 201, { id: 71, status: 'Draft' })
      }
      if (path.endsWith('/purchase-orders/71') && method === 'GET') {
        const posted = receiving?.status === 'Posted' ? receiving.quantity : 0
        return response(route, 200, { id: 71, locationId: 1, supplierId: 21,
          status: order.status, createdAtUtc: '2026-11-23T02:00:00Z', approvedAtUtc: null,
          lines: [{ id: 72, productId: 11, name: 'Blue Shirt', sku: 'BLUE-11',
            ...(converted ? { unitCode: 'BOX', baseUnitCode: 'KG', conversionFactor: factor,
              baseOrderedQuantity: 2 * factor, baseReceivedQuantity: posted * factor } : {}),
            orderedQuantity: 2, unitCost: 40, receivedQuantity: posted,
            remainingQuantity: 2 - posted }],
          receivings: receiving ? [{
            id: 91, status: receiving.status, createdAtUtc: '2026-11-23T02:01:00Z',
            postedAtUtc: receiving.status === 'Posted' ? '2026-11-23T02:02:00Z' : null,
            lines: [{ purchaseOrderLineId: 72, quantity: receiving.quantity }]
          }] : [] })
      }
      if (path.endsWith('/purchase-orders/71/approve') && method === 'POST') {
        assert.equal(order.status, 'Draft')
        order.status = 'Approved'
        return response(route, 200, { id: 71, status: 'Approved' })
      }
      if (path.endsWith('/purchase-orders/71/receivings') && method === 'POST') {
        assert.equal(order.status, 'Approved')
        const body = request.postDataJSON()
        assert.deepEqual(body.lines, [{ purchaseOrderLineId: 72, quantity: 2 }])
        receivingCreates++
        receiving = { quantity: 2, status: 'Draft' }
        return response(route, 201, { id: 91, status: 'Draft' })
      }
      if (path.endsWith('/purchase-orders/71/receivings/91/post') && method === 'POST') {
        postingAttempts++
        if (retryPosting && postingAttempts === 1)
          return response(route, 503, { message: 'Temporary posting outage' })
        assert.equal(receiving.status, 'Draft')
        receiving.status = 'Posted'
        stock += receiving.quantity * factor
        order.status = 'Closed'
        receivingPosts++
        return response(route, 200, { id: 91, status: 'Posted', orderClosed: true })
      }
      return response(route, 404, { message: 'Unexpected purchase route' })
    })
    await t.page.route(/\/api\/businesses\/1\/stock\/locations\/1(?:\?|$)/, route =>
      response(route, 200, {
        items: [{ id: 11, name: 'Blue Shirt', sku: 'BLUE-11',
          isActive: true, reorderLevel: 4, quantity: stock, hasStockRecord: stock > 0,
          inventoryValue: stock > 0 ? 80 : null }],
        total: 1, page: 1, pageSize: 20
      }))

    await t.login()
    await t.page.getByRole('heading', { name: 'Business Dashboard', exact: true }).waitFor()
    await t.page.locator('.app-sidebar .nav-entry').filter({ hasText: 'Purchase Orders' }).click()
    await t.page.getByRole('button', { name: /^New Purchase(?: Order)?$/ }).click()
    await t.page.locator('#purchase-supplier').click()
    await t.page.locator('#purchase-supplier-search-option-21').click()
    await t.page.getByRole('button', { name: 'Search items' }).click()
    await t.page.locator('#purchase-item-search-option-11').click()
    await t.page.getByText('Quantity and purchase rate use the selected purchase unit.', { exact: false }).waitFor()
    if (converted) {
      await t.page.getByLabel('Purchase unit for Blue Shirt').selectOption('32')
      await t.page.getByRole('spinbutton', { name: 'Blue Shirt quantity' }).fill('0.001')
      await t.page.getByRole('spinbutton', { name: 'Blue Shirt unit cost' }).fill('40')
      assert.equal(await t.page.getByRole('button', { name: 'Save Purchase' }).isDisabled(), true)
    }
    await t.page.getByRole('spinbutton', { name: 'Blue Shirt quantity' }).fill('2')
    await t.page.getByRole('spinbutton', { name: 'Blue Shirt unit cost' }).fill('40')
    assert.equal(await t.page.getByRole('button', { name: 'Save Draft', exact: true }).count(), 1,
      'Owner can still save unfinished purchase orders as Draft')
    if (converted) {
      await t.page.getByText('25 KG stock', { exact: true }).waitFor()
      await t.page.getByText('Rate / BOX', { exact: true }).waitFor()
      await t.page.getByText('Approx. 3.20 INR / KG', { exact: true }).waitFor()
    }
    await t.page.getByRole('button', { name: 'Save Purchase' }).click()
    await t.page.getByRole('heading', { name: 'Purchase order #71' }).waitFor()
    assert.equal(await t.page.getByRole('heading', { name: 'Purchase order list' }).count(), 0)
    await t.page.getByRole('button', { name: 'Receive goods' }).waitFor()
    assert.equal(order.status, 'Approved', 'Owner save must approve without a second click')
    assert.equal(stock, 0, 'Approval must not update stock')
    assert.equal(await t.page.getByRole('button', { name: 'Approve purchase order' }).count(), 0)
    await t.page.getByRole('button', { name: 'Back to orders' }).click()
    await t.page.getByRole('button', { name: 'Receive goods for purchase #71', exact: true }).click()
    await t.page.getByRole('form', { name: 'Goods receiving' }).waitFor()
    await t.page.getByRole('form', { name: 'Goods receiving' }).locator('thead th').filter({ hasText: /^Pending after$/ }).waitFor({ state: 'visible' })
    assert.equal(await t.page.getByRole('heading', { name: 'Receiving history' }).count(), 0)
    assert.equal(await t.page.getByRole('columnheader', { name: 'Ordered', exact: true }).count(), 0)
    await t.page.getByRole('button', { name: 'Back to purchase order' }).click()
    await t.page.getByRole('heading', { name: 'Receiving history' }).waitFor()
    await t.page.getByRole('button', { name: 'Receive goods' }).click()
    if (converted) {
      await t.page.getByRole('spinbutton', { name: 'Receive Blue Shirt' }).fill('0.001')
      assert.equal(await t.page.getByRole('button', { name: 'Confirm & Update Stock' }).isDisabled(), true)
    }
    await t.page.getByRole('spinbutton', { name: 'Receive Blue Shirt' }).fill('1')
    await t.page.getByText('Partial receiving — remaining items can be received later.', { exact: true }).waitFor()
    await t.page.getByRole('button', { name: 'Receive all remaining' }).click()
    await t.page.getByText('Complete receiving — all remaining items will be received.', { exact: true }).waitFor()
    if (converted) await t.page.getByText('25 KG stock', { exact: true }).waitFor()
    assert.equal(await t.page.getByRole('button', { name: 'Save Draft', exact: true }).count(), 1,
      'Unfinished receivings can still be saved as Draft')
    await t.page.getByRole('button', { name: 'Confirm & Update Stock' }).click()
    if (retryPosting) {
      await t.page.getByText('Receiving #91 was saved, but stock posting could not be confirmed.',
        { exact: false }).waitFor()
      await t.page.getByRole('button', { name: 'Post stock' }).waitFor()
      const draftRow = t.page.locator('tbody tr').filter({ hasText: '#91' })
      assert.match(await draftRow.innerText(), /Blue Shirt.*2[.]000/,
        'A saved draft must show its exact product and quantity before posting')
      assert.match(await draftRow.innerText(), /Draft/)
      assert.equal(stock, 0, 'A posting failure must not change stock')
      await t.page.getByRole('button', { name: 'Post stock' }).click()
    }
    await t.page.getByText('Receiving #91 posted.', { exact: false }).waitFor()
    await t.page.getByText(converted ? 'Blue Shirt · 2.000 BOX' : 'Blue Shirt · 2.000', { exact: true }).waitFor()
    assert.equal(await t.page.locator('tbody tr').filter({ hasText: '#91' })
      .getByRole('button', { name: 'Post stock' }).count(), 0,
      'Posted receipts must not offer another stock posting')
    assert.equal(receivingCreates, 1, 'Retry after a post failure must reuse the same saved draft')
    assert.equal(await t.page.getByRole('button', { name: 'Review and post' }).count(), 0,
      'Do not reopen a redundant confirmation step after posting')
    assert.equal(receivingPosts, 1, 'Stock posting must only submit once')
    assert.equal(order.status, 'Closed')
    assert.equal(stock, 2 * factor)
    await t.page.locator('.app-sidebar .nav-entry').filter({ hasText: 'Inventory' }).click()
    const stockRow = t.page.locator('.retail-stock-list tbody tr').filter({ hasText: 'Blue Shirt' })
    await stockRow.getByText((2 * factor).toFixed(3)).waitFor()
    assert.equal(await stockRow.locator('td').nth(2).locator('strong').innerText(), (2 * factor).toFixed(3))
    await stockRow.getByText('Stock value: 80.00', { exact: true }).waitFor()
    await t.check()
    await t.context.close()
    console.log(converted ? 'PASS converted purchase and receiving validates exact base quantity' : retryPosting
      ? 'PASS saved receiving draft recovers from failed post without duplicate stock'
      : 'PASS one-click Owner save+approve, receive+post and inventory refresh')
  }

  {
    const t = await scenario('direct-mixed-purchase-recovery', {
      role: 'Owner', hasProducts: true, productsFixture: true
    })
    let historyReads = 0
    await t.page.route('**/api/businesses/1/purchase-price-history?*', route => {
      const params = new URL(route.request().url()).searchParams
      assert.equal(params.get('productIds'), '11')
      assert.equal(params.get('supplierId'), '21')
      assert.equal(params.get('locationId'), '1')
      historyReads++
      const items = [{ productId: 11, supplierId: 21, supplierName: 'Wholesaler',
        postedAtUtc: '2026-11-25T02:00:00Z', quantity: 2, unitCost: 37.5, factor: 12.5, unitCode: 'BOX', amount: 75, baseRate: 3 }]
      if (params.get('compare') === 'true') items.push({ productId: 11, supplierId: 22, supplierName: 'Other supplier',
        postedAtUtc: '2026-11-24T02:00:00Z', quantity: 10, unitCost: 2.8, factor: 1, unitCode: 'KG', amount: 28, baseRate: 2.8 })
      return response(route, 200, { products: [{ id: 11, stock: 25, salePrice: 5 }], items, hasMore: false })
    })
    await t.page.route('**/api/businesses/1/products?*', route =>
      response(route, 200, { items: [{ id: 11, name: 'Blue Shirt', sku: 'BLUE-11',
        unitCode: 'KG', salePrice: 5, isActive: true, conversions: [{ unitId: 32, unitCode: 'BOX', factor: 12.5, isActive: true }] }],
        total: 1, page: 1, pageSize: 20 }))
    let saved = null
    let writes = 0
    let returned = false
    let credited = false
    const originalLines = [
      { id: 72, productId: 11, name: 'Blue Shirt', sku: 'BLUE-11', unitCode: 'BOX',
        baseUnitCode: 'KG', conversionFactor: 12.5, baseOrderedQuantity: 12.5, baseReceivedQuantity: 12.5,
        orderedQuantity: 1, unitCost: 40, receivedQuantity: 1, remainingQuantity: 0 },
      { id: 73, productId: 11, name: 'Blue Shirt', sku: 'BLUE-11', unitCode: 'KG',
        baseUnitCode: 'KG', conversionFactor: 1, baseOrderedQuantity: 2, baseReceivedQuantity: 2,
        orderedQuantity: 2, unitCost: 3, receivedQuantity: 2, remainingQuantity: 0 }
    ]
    await t.page.route('**/api/businesses/1/purchase-orders**', async route => {
      const request = route.request()
      const path = new URL(request.url()).pathname
      const method = request.method()
      if (path.endsWith('/purchase-orders') && method === 'GET')
        return response(route, 200, { items: [], total: 0, page: 1, pageSize: 20 })
      if (path.endsWith('/purchase-orders') && method === 'POST') {
        const body = request.postDataJSON()
        assert.equal(body.locationId, 1)
        assert.equal(body.supplierId, 21)
        assert.deepEqual(body.lines, [
          { productId: 11, quantity: 1, unitCost: 40, expectedBaseUnitCode: 'KG', unitId: 32, expectedFactor: 12.5, expectedSalePrice: 5, proposedSalePrice: 6 },
          { productId: 11, quantity: 2, unitCost: 3, expectedBaseUnitCode: 'KG', expectedSalePrice: 5, proposedSalePrice: 6 }
        ])
        assert.deepEqual(body.directInvoice, { reference: 'DIRECT-001', paidAmount: 10, paymentReference: 'PAY-001', confirmed: true })
        writes++
        if (!saved) { saved = body; return route.abort('failed') }
        assert.deepEqual(body, saved, 'Recovery must resend exactly the same purchase and operation key')
        return response(route, 200, { id: 71, status: 'Closed' })
      }
      if (path.endsWith('/purchase-orders/71') && method === 'GET')
        return response(route, 200, { id: 71, locationId: 1, supplierId: 21, status: 'Closed',
          lines: originalLines, receivings: [{ id: 91, status: 'Posted', createdAtUtc: '2026-11-23T02:01:00Z',
            lines: [{ purchaseOrderLineId: 72, quantity: 1, previousSalePrice: 5, resultingSalePrice: 6, salePriceOutcome: 'Applied' }, { purchaseOrderLineId: 73, quantity: 2 }] }] })
      if (path.endsWith('/receivings/91/returns') && method === 'GET')
        return response(route, 200, { lines: [
          { id: 92, name: 'Blue Shirt', unitCode: 'BOX', factor: 12.5, baseUnitCode: 'KG', unitCost: 40,
            quantity: 1, returned: returned ? 1 : 0, remaining: returned ? 0 : 1 },
          { id: 93, name: 'Blue Shirt', unitCode: 'KG', factor: 1, baseUnitCode: 'KG', unitCost: 3,
            quantity: 2, returned: 0, remaining: 2 }
        ], history: returned ? [{ id: 94, receivingLineId: 92, quantity: 1, reason: 'Damaged carton', postedAtUtc: '2026-11-23T02:05:00Z' }] : [] })
      if (path.endsWith('/receivings/91/returns') && method === 'POST') {
        assert.equal(returned, false)
        const body = request.postDataJSON()
        assert.equal(body.receivingLineId, 92)
        assert.equal(body.quantity, 1)
        assert.equal(body.expectedReturned, 0)
        returned = true
        return response(route, 200, { id: 94, receivingLineId: 92, quantity: 1, requestKey: body.requestKey })
      }
      if (path.endsWith('/receivings/91/supplier-account') && method === 'GET')
        return response(route, 200, { invoiceId: 95, currencyCode: 'INR', billed: 46, paid: 10,
          credited: credited ? 40 : 0, outstanding: credited ? -4 : 36, receivedValue: 46, canPost: true,
          returns: returned && !credited ? [{ id: 94, quantity: 1, reason: 'Damaged carton', name: 'Blue Shirt', unitCode: 'BOX', expectedCredit: 40 }] : [],
          items: [], hasMore: false })
      if (path.endsWith('/receivings/91/supplier-account') && method === 'POST') {
        const body = request.postDataJSON()
        assert.equal(body.kind, 'CreditNote')
        assert.equal(body.amount, 40)
        assert.equal(body.purchaseReturnId, 94)
        assert.equal(body.expectedOutstanding, 36)
        credited = true
        return response(route, 200, { id: 96, receivingId: 91, ...body })
      }
      throw new Error('Unexpected direct purchase route: ' + method + ' ' + path)
    })
    await t.login()
    await t.page.locator('.app-sidebar .nav-entry').filter({ hasText: 'Purchase Orders' }).click()
    await t.page.getByRole('button', { name: /^New Purchase(?: Order)?$/ }).click()
    await t.page.locator('#purchase-supplier').click()
    await t.page.locator('#purchase-supplier-search-option-21').click()
    await t.page.locator('#purchase-product').fill('BLUE-11')
    await t.page.locator('#purchase-product').press('Enter')
    await t.page.getByLabel('Purchase unit for Blue Shirt').selectOption('32')
    await t.page.getByRole('spinbutton', { name: 'Blue Shirt quantity' }).fill('1')
    await t.page.getByRole('spinbutton', { name: 'Blue Shirt unit cost' }).fill('40')
    await t.page.locator('#purchase-product').fill('BLUE-11')
    await t.page.locator('#purchase-product').press('Enter')
    await t.page.locator('#purchase-qty-11').fill('2')
    await t.page.getByRole('spinbutton', { name: 'Blue Shirt unit cost' }).nth(1).fill('3')
    const sellingPrices = t.page.getByRole('spinbutton', { name: 'Blue Shirt selling price per KG', exact: true })
    assert.equal(await sellingPrices.nth(0).inputValue(), '5.00')
    assert.equal(await sellingPrices.nth(1).inputValue(), '5.00')
    await sellingPrices.nth(0).fill('6')
    assert.equal(await sellingPrices.nth(1).inputValue(), '6')
    await t.page.getByText(/Total:.*46[.]00/).waitFor()
    await t.page.getByText(/Last purchase:.*37[.]50.*BOX/).waitFor()
    await t.page.getByText(/Rate difference:.*2[.]50/).waitFor()
    const beforeCompare = historyReads
    await t.page.getByRole('button', { name: 'Compare supplier rates' }).first().click()
    const comparisonRow = t.page.getByRole('row').filter({ hasText: 'Other supplier' })
    await comparisonRow.getByText(/35[.]00.*BOX/).waitFor()
    assert.equal(historyReads, beforeCompare + 1)
    await t.page.getByRole('button', { name: 'Close comparison' }).click()
    await t.page.getByLabel('Goods and invoice received — post direct purchase').check()
    await t.page.locator('#direct-invoice-reference').fill('DIRECT-001')
    await t.page.locator('#direct-paid').fill('10')
    await t.page.locator('#direct-payment-reference').fill('PAY-001')
    await t.page.getByText(/Supplier outstanding:.*36[.]00/).waitFor()
    await t.page.getByLabel(/Goods received and actual invoice\/payment verified/).check()
    await t.page.getByRole('button', { name: 'Save Purchase & Update Stock' }).click()
    await t.page.getByText(/Purchase save status is unresolved/).waitFor()
    await t.page.getByRole('button', { name: 'Retry original purchase request' }).click()
    await t.page.getByText('Purchase invoice, stock and supplier account posted.').waitFor()
    await t.page.getByText(/Selling price updated:/).waitFor()
    await t.page.getByRole('button', { name: 'Returns', exact: true }).click()
    const ret = t.page.getByRole('dialog', { name: 'Purchase returns' })
    await ret.locator('#purchase-return-line').selectOption('92')
    await ret.locator('#purchase-return-quantity').fill('1')
    await ret.getByText('Stock deduction: 12.5 KG').waitFor()
    await ret.locator('#purchase-return-reason').fill('Damaged carton')
    t.page.once('dialog', dialog => dialog.accept())
    await ret.getByRole('button', { name: 'Post purchase return' }).click()
    await ret.getByText('Purchase return #94 posted. Stock updated.').waitFor()
    await ret.getByRole('button', { name: 'Close', exact: true }).click()
    await t.page.getByRole('button', { name: 'Supplier account', exact: true }).click()
    const account = t.page.getByRole('dialog', { name: 'Supplier account' })
    await account.locator('#supplier-document-kind').selectOption('CreditNote')
    await account.locator('#supplier-return-id').selectOption('94')
    assert.equal(await account.locator('#supplier-document-amount').inputValue(), '40.00')
    await account.locator('#supplier-document-ref').fill('CN-001')
    await account.getByLabel('I verified the actual supplier document and amount.').check()
    await account.getByRole('button', { name: 'Post supplier document' }).click()
    await account.getByText('Net supplier credit: INR 4.00').waitFor()
    assert.equal(writes, 2)
    assert.equal(returned, true)
    assert.equal(credited, true)
    await t.check()
    await t.context.close()
    console.log('PASS direct mixed-unit purchase recovers original request and reconciles return credit')
  }

  {
    const t = await scenario('owner-optional-purchase-draft', {
      role: 'Owner', hasProducts: true, productsFixture: true
    })
    let orderCreated = 0
    let approvals = 0
    let status = 'Draft'
    await t.page.route('**/api/businesses/1/purchase-orders**', route => {
      const path = new URL(route.request().url()).pathname
      const method = route.request().method()
      if (path.endsWith('/purchase-orders') && method === 'GET')
        return response(route, 200, { items: [], total: 0, page: 1, pageSize: 20 })
      if (path.endsWith('/purchase-orders') && method === 'POST') {
        orderCreated++
        return response(route, 201, { id: 82, status: 'Draft' })
      }
      if (path.endsWith('/purchase-orders/82') && method === 'GET')
        return response(route, 200, {
          id: 82, locationId: 1, supplierId: 21, status,
          lines: [{ id: 83, productId: 11, name: 'Blue Shirt', sku: 'BLUE-11',
            orderedQuantity: 1, unitCost: 0, receivedQuantity: 0, remainingQuantity: 1 }],
          receivings: []
        })
      if (path.endsWith('/purchase-orders/82/approve') && method === 'POST') {
        approvals++
        status = 'Approved'
        return response(route, 200, { id: 82, status })
      }
      return response(route, 404, { message: 'Unexpected purchase route' })
    })
    await t.login()
    await t.page.locator('.app-sidebar .nav-entry').filter({ hasText: 'Purchase Orders' }).click()
    await t.page.getByRole('button', { name: /^New Purchase(?: Order)?$/ }).click()
    await t.page.locator('#purchase-supplier').click()
    await t.page.locator('#purchase-supplier-search-option-21').click()
    await t.page.getByRole('button', { name: 'Search items' }).click()
    await t.page.locator('#purchase-item-search-option-11').click()
    await t.page.getByRole('spinbutton', { name: 'Blue Shirt unit cost' }).fill('0')
    await t.page.getByRole('button', { name: 'Save Draft', exact: true }).click()
    await t.page.getByRole('heading', { name: 'Purchase order #82' }).waitFor()
    await t.page.getByRole('button', { name: 'Approve purchase order' }).waitFor()
    assert.equal(orderCreated, 1)
    assert.equal(approvals, 0, 'Saving an unfinished Owner draft must not auto-approve')
    await t.page.getByRole('button', { name: 'Approve purchase order' }).click()
    await t.page.getByRole('button', { name: 'Receive goods' }).waitFor()
    assert.equal(approvals, 1)
    await t.check()
    await t.context.close()
    console.log('PASS Owner Save Draft stays pending until explicit approval')
  }

  {
    const t = await scenario('manager-purchase-owner-approval-boundary', {
      role: 'Manager', hasProducts: true, productsFixture: true
    })
    let createCount = 0
    let approvalRequests = 0
    await t.page.route('**/api/businesses/1/purchase-orders**', route => {
      const path = new URL(route.request().url()).pathname
      const method = route.request().method()
      if (path.endsWith('/purchase-orders') && method === 'GET')
        return response(route, 200, { items: [], total: 0, page: 1, pageSize: 20 })
      if (path.endsWith('/purchase-orders') && method === 'POST') {
        createCount++
        return response(route, 201, { id: 81, status: 'Draft' })
      }
      if (path.endsWith('/purchase-orders/81') && method === 'GET')
        return response(route, 200, {
          id: 81, locationId: 1, supplierId: 21, status: 'Draft',
          lines: [{ id: 82, productId: 11, name: 'Blue Shirt', sku: 'BLUE-11',
            orderedQuantity: 2, unitCost: 40, receivedQuantity: 0, remainingQuantity: 2 }],
          receivings: []
        })
      if (path.endsWith('/approve')) approvalRequests++
      return response(route, 403, { message: 'Owner approval required' })
    })
    await t.login()
    await t.page.locator('.app-sidebar .nav-entry').filter({ hasText: 'Purchase Orders' }).click()
    await t.page.getByRole('button', { name: /^New Purchase(?: Order)?$/ }).click()
    await t.page.locator('#purchase-supplier').click()
    await t.page.locator('#purchase-supplier-search-option-21').click()
    await t.page.getByRole('button', { name: 'Search items' }).click()
    await t.page.locator('#purchase-item-search-option-11').click()
    await t.page.getByRole('spinbutton', { name: 'Blue Shirt unit cost' }).fill('40')
    await t.page.getByRole('button', { name: 'Submit for Approval' }).click()
    await t.page.getByRole('heading', { name: 'Purchase order #81' }).waitFor()
    await t.page.getByText('Awaiting owner approval').waitFor()
    assert.equal(createCount, 1, 'Manager creates one draft order')
    assert.equal(approvalRequests, 0, 'Manager must never invoke Owner approval')
    assert.equal(await t.page.getByRole('button', { name: 'Approve purchase order' }).count(), 0)
    await t.check()
    await t.context.close()
    console.log('PASS Manager submits one PO draft without Owner approval privileges')
  }

  {
    const t = await scenario('owner-cash-summary-integrated', {
      role: 'Owner', hasProducts: true, cashSalesFixture: true
    })
    await t.login()
    await t.page.getByRole('heading', { name: 'Business Dashboard', exact: true }).waitFor()
    await t.page.locator('.business-kpi-card').first().waitFor()
    assert.equal(await t.page.locator('.business-kpi-card').count(), 2,
      'Only verified cash metrics should occupy KPI cards')
    const heights = await t.page.locator('.business-kpi-card').evaluateAll(cards =>
      cards.map(card => card.getBoundingClientRect().height))
    assert.ok(Math.max(...heights) - Math.min(...heights) <= 1,
      'Verified KPI cards stay aligned in the desktop row')
    assert.ok((await t.page.locator('.business-kpi-card').first().innerText()).includes('150.25'),
      'Cash total must come from the API response')
    assert.ok((await t.page.locator('.business-kpi-card').nth(1).innerText()).includes('2'),
      'Bill count must come from the API response')
    await t.page.getByText('Cash receipt #41').waitFor()
    assert.equal(await t.page.locator('.business-receipt-activity li').count(), 1)
    await t.screenshot('BUS-01-cash-summary-integrated-desktop')
    await t.check()
    await t.context.close()
    console.log('PASS BUS-01 owner summary consumes the cash API contract')
  }

  {
    const t = await scenario('owner-financial-dashboard', {role:'Owner',hasProducts:true,stockAlertsFixture:true,pendingApprovals:3,ownerPos:true,locationCount:2})
    const calls = {dashboard:0,sales:0,invoices:0,outstanding:0}
    t.page.on('request', request => {
      if (new URL(request.url()).pathname === '/api/businesses/1/dashboard') calls.dashboard++
    })
    let failSales=false
    await t.page.route('**/api/businesses/1/cash-sales/daily-report?*', route=>{
      calls.sales++
      const q=new URL(route.request().url()).searchParams
      assert.equal(q.get('includeCredit'),'true')
      if (failSales) return response(route,503,{message:'Fixture outage'})
      const rows=q.get('locationId')==='1' ? [] : [
        {currencyCode:'INR',receiptCount:4,salesTotal:300,refundTotal:40,netSales:260,cashSales:180,creditSales:120,creditCollections:70},
        {currencyCode:'USD',receiptCount:1,salesTotal:25,refundTotal:5,netSales:20,cashSales:25,creditSales:0,creditCollections:0}
      ]
      return response(route,200,{date:q.get('date'),timeZoneId:'Asia/Kolkata',totals:rows})
    })
    await t.page.route('**/api/businesses/1/cash-sales/business-receipts?*',route=>{
      calls.invoices++
      const q=new URL(route.request().url()).searchParams
      assert.equal(q.get('payment'),'All'); assert.equal(q.get('page'),'1'); assert.equal(q.get('fromDate'),q.get('toDate'))
      const items=q.get('locationId')==='1' ? [] : [
        {id:81,locationId:2,locationName:'Second Location',currencyCode:'INR',total:120,postedAtUtc:q.get('fromDate')+'T06:00:00Z',paymentMethod:'Credit',status:'Posted'},
        {id:80,locationId:2,locationName:'Second Location',currencyCode:'INR',total:180,postedAtUtc:q.get('fromDate')+'T05:00:00Z',paymentMethod:'Cash',status:'Partial return'}
      ]
      return response(route,200,{items,total:items.length,pageSize:10,hasMore:false,totals:[]})
    })
    await t.page.route('**/api/businesses/1/customers/outstanding-report?*',route=>{
      calls.outstanding++
      const q=new URL(route.request().url()).searchParams
      assert.equal(q.has('locationId'),false); assert.equal(q.has('date'),false)
      return response(route,200,{businessDate:'2026-11-22',timeZoneId:'Asia/Kolkata',totals:[{currencyCode:'INR',outstanding:500,notDue:375,overdue:125,days1To30:125,days31To60:0,days61To90:0,daysOver90:0,invoiceCount:1}],items:[],page:1,hasMore:false})
    })
    await t.login()
    const metric=(id,code='INR')=>t.page.locator('[data-metric="'+id+'"][data-currency="'+code+'"] strong')
    await metric('netSales').waitFor(); await metric('outstanding').waitFor(); await t.page.locator('[data-invoice-id="81"]').waitFor()
    assert.deepEqual(calls,{dashboard:1,sales:1,invoices:1,outstanding:1},'Exactly four initial data requests')
    for(const [id,expected] of Object.entries({netSales:'260.00',cashSales:'180.00',creditSales:'120.00',refundTotal:'40.00',creditCollections:'70.00',receiptCount:'4',outstanding:'500.00',overdue:'125.00'}))
      assert.ok((await metric(id).innerText()).includes(expected),id)
    assert.ok((await metric('netSales','USD').innerText()).includes('20.00'))
    assert.equal(await t.page.locator('[data-metric="lowStock"]').innerText(),'1')
    assert.equal(await t.page.locator('[data-metric="outOfStock"]').innerText(),'1')
    assert.equal(await t.page.locator('[data-metric="pendingApprovals"]').innerText(),'3')
    assert.match(await t.page.locator('[data-invoice-id="81"]').innerText(),/Credit/)
    assert.match(await t.page.locator('[data-invoice-id="80"]').innerText(),/Cash/)
    await t.page.getByLabel('Branch',{exact:true}).selectOption('1')
    await t.page.waitForFunction(()=>document.querySelector('[data-metric="netSales"] strong')?.textContent?.includes('0.00') && !document.querySelector('[data-currency="USD"]'))
    await t.page.getByText('No posted invoices for this date and branch.').waitFor()
    assert.equal(calls.outstanding,1,'Branch filter must not refetch all-location receivables')
    assert.ok((await metric('outstanding').innerText()).includes('500.00'))
    failSales=true
    await t.page.getByLabel('Branch',{exact:true}).selectOption('0')
    await t.page.getByRole('alert').filter({hasText:'Report unavailable.'}).waitFor()
    assert.equal(await metric('netSales').count(),0,'Failed report is not zero and not stale data')
    assert.ok((await metric('overdue').innerText()).includes('125.00'))
    failSales=false
    await t.page.getByRole('region',{name:'Sales performance'}).getByRole('button',{name:'Retry',exact:true}).click()
    await metric('netSales').waitFor()
    assert.ok((await metric('netSales').innerText()).includes('260.00'))
    for (const [lang,previous,heading,direction] of [['en','Language','Business Dashboard','ltr'],['hi','Language','व्यवसाय डैशबोर्ड','ltr'],['ar','भाषा','لوحة تحكم الأعمال','rtl']]) {
      await t.page.getByRole('combobox',{name:previous,exact:true}).selectOption(lang)
      await t.page.getByRole('heading',{name:heading,exact:true}).waitFor()
      await t.page.waitForFunction(d=>document.documentElement.dir===d,direction)
      const n = value => value.toLocaleString(lang)
      const approvalLabel = lang === 'hi' ? n(3)+' मसौदा खरीद आदेश देखें' : lang === 'ar' ? 'مراجعة '+n(3)+' طلبات شراء مسودة' : 'Review 3 draft purchase orders'
      const stockLabel = lang === 'hi' ? n(2)+' स्टॉक अलर्ट · '+n(1)+' स्टॉक समाप्त' : lang === 'ar' ? n(2)+' تنبيه مخزون · '+n(1)+' نفاد المخزون' : '2 stock alerts · 1 out of stock'
      await t.page.getByRole('button',{name:approvalLabel,exact:true}).waitFor()
      await t.page.getByText(stockLabel,{exact:true}).waitFor()
      for(const width of [360,390,768,1024,1366,1920]) {
        await t.page.setViewportSize({width,height:820})
        assert.ok(await t.page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+1),lang+' at '+width)
        await t.screenshot('owner-financial-'+lang+'-'+width)
      }
    }
    await t.page.getByRole('combobox',{name:'اللغة',exact:true}).selectOption('en')
    assert.equal(calls.outstanding,1,'Locale changes must not fetch reports')
    await t.page.getByRole('region',{name:'Customer financials'}).getByRole('button',{name:'Open report'}).click()
    await t.page.getByRole('tab',{name:'Outstanding',exact:true}).waitFor()
    assert.equal(await t.page.getByRole('tab',{name:'Outstanding',exact:true}).getAttribute('aria-selected'),'true')
    await t.page.locator('.app-sidebar').getByRole('button',{name:'Dashboard',exact:true}).click()
    await t.page.getByRole('region',{name:'Sales performance'}).waitFor()
    await t.page.getByLabel('Business date',{exact:true}).fill('2026-11-20')
    await t.page.getByLabel('Branch',{exact:true}).selectOption('1')
    await t.page.getByText('No posted invoices for this date and branch.').waitFor()
    const reportRequest = t.page.waitForRequest(request => {
      const url = new URL(request.url())
      return url.pathname.endsWith('/cash-sales/daily-report') && url.searchParams.get('date') === '2026-11-20' && url.searchParams.get('locationId') === '1' && url.searchParams.get('includeCredit') === 'true'
    })
    await t.page.getByRole('region',{name:'Sales performance'}).getByRole('button',{name:'Open report'}).click()
    await reportRequest
    assert.equal(await t.page.getByLabel('Business date',{exact:true}).inputValue(),'2026-11-20')
    assert.equal(await t.page.getByLabel('Sales scope',{exact:true}).inputValue(),'all')
    await t.page.locator('.app-sidebar').getByRole('button',{name:'Dashboard',exact:true}).click()
    await t.page.getByRole('region',{name:'Sales performance'}).waitFor()
    await t.page.getByLabel('Business date',{exact:true}).fill('2026-11-21')
    await t.page.getByLabel('Branch',{exact:true}).selectOption('1')
    await t.page.getByText('No posted invoices for this date and branch.').waitFor()
    const invoiceRequest = t.page.waitForRequest(request => {
      const url = new URL(request.url())
      return url.pathname.endsWith('/cash-sales/business-receipts') && url.searchParams.get('fromDate') === '2026-11-21' && url.searchParams.get('toDate') === '2026-11-21' && url.searchParams.get('locationId') === '1'
    })
    await t.page.getByRole('button',{name:'View invoices',exact:true}).click()
    await invoiceRequest
    assert.equal(await t.page.getByLabel('From date',{exact:true}).inputValue(),'2026-11-21')
    assert.equal(await t.page.getByLabel('To date',{exact:true}).inputValue(),'2026-11-21')
    await t.check(); await t.context.close()
    console.log('PASS Owner dashboard reports, financial scopes, four requests, currency separation, failure recovery and 18 visual cases')
  }

  {
    const t = await scenario('owner-live-refresh', {
      role: 'Owner', hasProducts: true, cashSalesFixture: true, ownerPos: true
    })
    await t.login()
    await t.page.getByRole('heading', { name: 'Business Dashboard', exact: true }).waitFor()
    let total = 370.50
    let status = 200
    let calls = 0
    await t.page.route('**/api/businesses/1/dashboard', route => {
      calls++
      if (status !== 200) return response(route, status, { message: 'Temporary outage' })
      const result = dashboard('Owner', true, 0, 1, 1, true, false, true)
      result.cashSalesToday.total = total
      return response(route, 200, result)
    })
    await t.page.locator('.app-sidebar .nav-entry').filter({ hasText: 'Products' }).first().click()
    await t.page.locator('.app-sidebar .nav-entry').filter({ hasText: 'Dashboard' }).first().click()
    await t.page.waitForFunction(() => document.querySelector('.business-kpi-card')?.textContent?.includes('370.5'))
    assert.ok(calls > 0, 'Dashboard return reloads the latest API totals')

    total = 410.75
    await t.page.locator('.app-sidebar .nav-entry').filter({ hasText: 'Open POS Checkout' }).click()
    await t.page.locator('.pos-shell').waitFor()
    await t.page.getByRole('button', { name: /Exit POS/ }).click()
    await t.page.waitForFunction(() => document.querySelector('.business-kpi-card')?.textContent?.includes('410.75'))
    assert.ok(calls > 1, 'POS exit reloads the owner dashboard')

    status = 503
    await t.page.locator('.app-sidebar .nav-entry').filter({ hasText: 'Dashboard' }).first().click()
    await t.page.getByText('Dashboard refresh failed.', { exact: false }).waitFor()
    assert.equal(await t.page.getByRole('heading', { name: 'Business Dashboard', exact: true }).count(), 1)
    assert.ok((await t.page.locator('.business-kpi-card').first().innerText()).includes('410.75'))

    status = 404
    await t.page.locator('.app-sidebar .nav-entry').filter({ hasText: 'Dashboard' }).first().click()
    await t.page.getByRole('heading', { name: 'Choose a business' }).waitFor()
    assert.equal(await t.page.locator('.business-kpi-card').count(), 0)
    await t.check()
    await t.context.close()
    console.log('PASS BUS-01 fresh API totals, POS return, outage fallback and access loss')
  }

  {
    const t = await scenario('owner-invoice-print-preferences', {
      role: 'Owner', hasProducts: true, ownerPos: true
    })
    let putCount = 0
    let current = {
      paperSize: 'Thermal80', autoOpen: false, showTime: true, showUnitPrice: true,
      showCashReceived: true, showChange: true, showFooter: true,
      footerText: 'Thank you for shopping!', revision: 0,
      mandatoryFields: ['Business name', 'Receipt number', 'Date',
        'Items and quantities', 'Line totals', 'Total payable'],
      rendererAvailable: false
    }
    await t.page.route('**/api/businesses/1/receipt-settings', route => {
      if (route.request().method() === 'GET') return response(route, 200, current)
      assert.equal(route.request().method(), 'PUT')
      const requested = route.request().postDataJSON()
      assert.equal(requested.expectedRevision, current.revision)
      assert.ok(requested.reason.length >= 10)
      putCount++
      current = { ...current, ...requested, revision: current.revision + 1 }
      return response(route, 200, { settings: current, unchanged: false })
    })
    await t.login()
    await t.page.locator('.business-preview-nav').filter({ hasText: 'Business Settings' }).click()
    await t.page.getByRole('tab', { name: 'Invoice & Print' }).click()
    await t.page.getByRole('form', { name: 'Invoice print settings' }).waitFor()
    await t.page.getByText(/RDLC render\/print adapter is not connected yet/).waitFor()
    assert.ok((await t.page.getByText(/Always shown:/).innerText()).includes('Total payable'))
    await t.page.locator('#receipt-paper-size').selectOption('A4')
    await t.page.locator('#receipt-auto-open').selectOption('auto')
    await t.page.locator('#receipt-showTime').uncheck()
    await t.page.locator('#receipt-showUnitPrice').uncheck()
    await t.page.locator('#receipt-footer-text').fill('Please visit again')
    await t.page.locator('#receipt-settings-reason').fill('Retail owner approved this compact printed layout')
    await t.page.getByRole('button', { name: 'Save print settings' }).click()
    await t.page.locator('.action-feedback--success').waitFor()
    assert.equal(putCount, 1)
    assert.equal(current.paperSize, 'A4')
    assert.equal(current.autoOpen, true)
    assert.equal(current.showUnitPrice, false)
    assert.equal(current.revision, 1)
    await t.page.getByRole('tab', { name: 'General' }).click()
    await t.page.getByRole('tab', { name: 'Invoice & Print' }).click()
    assert.equal(await t.page.locator('#receipt-paper-size').inputValue(), 'A4')
    assert.equal(await t.page.locator('#receipt-auto-open').inputValue(), 'auto')
    assert.equal(await t.page.locator('#receipt-showTime').isChecked(), false)
    assert.equal(await t.page.locator('#receipt-showUnitPrice').isChecked(), false)
    assert.equal(await t.page.locator('#receipt-footer-text').inputValue(), 'Please visit again')
    await t.check()
    await t.context.close()
    console.log('PASS owner receipt preferences save/reload, mandatory fields and renderer-disabled notice')
  }

  {
    const t = await scenario('owner-billing-methods', {
      role: 'Owner', hasProducts: true, ownerPos: true
    })
    let cashOn = true
    let revision = 0
    let saves = 0
    let allowFirstSave
    let firstSaveStarted
    const firstSaveStartedPromise = new Promise(resolve => { firstSaveStarted = resolve })
    const firstSaveHold = new Promise(resolve => { allowFirstSave = resolve })
    await t.page.route('**/api/businesses/1/dashboard', route => response(route, 200, {
      ...dashboard('Owner', true, 0, 1, 1, false, false, true),
      cashPaymentEnabled: cashOn
    }))
    await t.page.route('**/api/businesses/1/billing-settings', async route => {
      if (route.request().method() === 'GET') return response(route, 200, {
        cashSalesEnabled: cashOn, creditSalesEnabled: false, creditAvailable: false,
        revision, salesPaused: !cashOn
      })
      assert.equal(route.request().method(), 'PUT')
      const input = route.request().postDataJSON()
      assert.equal(input.expectedRevision, revision)
      assert.equal(input.creditSalesEnabled, false)
      assert.ok(input.reason.length >= 10)
      saves++
      if (saves === 1) {
        firstSaveStarted()
        await firstSaveHold
      }
      cashOn = input.cashSalesEnabled
      revision++
      return response(route, 200, {
        settings: { cashSalesEnabled: cashOn, creditSalesEnabled: false,
          creditAvailable: false, revision, salesPaused: !cashOn },
        unchanged: false
      })
    })
    await t.page.route('**/api/businesses/1/cash-sales/products*', route => response(route, 200, [{
      id: 11, name: 'Preview Receipt Item', sku: 'PRE-11', barcode: null,
      salePrice: 10, available: 5, unitCode: 'PCS'
    }]))
    await t.login()
    await t.page.locator('.business-preview-nav').filter({ hasText: 'Business Settings' }).click()
    await t.page.getByRole('tab', { name: 'Billing & Payments' }).click()
    await t.page.getByRole('form', { name: 'Billing & Payments settings' }).waitFor()
    const cashToggle = t.page.locator('#billing-cash-toggle')
    const creditToggle = t.page.locator('#billing-credit-toggle')
    assert.equal(await cashToggle.isChecked(), true)
    assert.equal(await creditToggle.isDisabled(), true, 'Unreleased credit cannot be enabled')
    await cashToggle.uncheck()
    await t.page.getByLabel('Reason for changing billing settings')
      .fill('Owner paused the store cash register')
    await t.page.getByRole('button', { name: 'Save billing settings' }).click()
    await firstSaveStartedPromise
    await t.page.locator('.action-feedback--saving').waitFor()
    assert.equal(await t.page.getByRole('button', { name: 'Saving…' }).isDisabled(), true,
      'Shared action button blocks repeat submit while request is pending')
    assert.equal(saves, 1)
    allowFirstSave()
    await t.page.locator('.action-feedback--success').waitFor()
    await t.page.getByText('Billing preferences saved.', { exact: false }).waitFor()
    assert.equal(saves, 1)
    assert.equal(cashOn, false)
    await t.page.locator('.app-sidebar .nav-entry').filter({ hasText: 'Open POS Checkout' }).click()
    await t.page.getByText(/Cash checkout is disabled in Business Settings/).waitFor()
    assert.equal(await t.page.getByRole('button', { name: /Add Preview Receipt Item/ }).isDisabled(), true)
    assert.equal(await t.page.getByRole('button', { name: 'Receipt history' }).isDisabled(), false)
    await t.check()
    await t.context.close()
    console.log('PASS BUS-54 Owner persists Cash OFF and POS stays history-accessible; Credit locked')
  }

  {
    const t = await scenario('owner-credit-settings-released', {
      role: 'Owner', hasProducts: true, ownerPos: true
    })
    let credit = false
    let revision = 0
    let saves = 0
    await t.page.route('**/api/businesses/1/billing-settings', async route => {
      const settings = () => ({ cashSalesEnabled: true, creditSalesEnabled: credit,
        creditAvailable: true, revision, salesPaused: false })
      if (route.request().method() === 'GET') return response(route, 200, settings())
      const body = route.request().postDataJSON()
      assert.equal(body.expectedRevision, revision)
      assert.equal(body.cashSalesEnabled, true)
      credit = body.creditSalesEnabled
      revision++
      saves++
      return response(route, 200, { settings: settings(), unchanged: false })
    })
    await t.login()
    await t.page.locator('.business-preview-nav').filter({ hasText: 'Business Settings' }).click()
    await t.page.getByRole('tab', { name: 'Billing & Payments' }).click()
    const toggle = t.page.locator('#billing-credit-toggle')
    await toggle.check()
    await t.page.getByLabel('Reason for changing billing settings').fill('Owner approved customer credit pilot')
    await t.page.getByRole('button', { name: 'Save billing settings' }).click()
    await t.page.locator('.action-feedback--success').waitFor()
    assert.equal(saves, 1)
    assert.equal(credit, true)
    await t.check()
    await t.context.close()
    console.log('PASS owner can enable credit only when released by host')
  }

  {
    const t = await scenario('owner-unpaid-credit-return', {
      role: 'Owner', hasProducts: true, ownerPos: true
    })
    let returned = null
    let writes = 0
    await t.page.route('**/api/businesses/1/cash-sales/business-receipts?*', route =>
      response(route, 200, { items: [{ id: 83, locationId: 1, locationName: 'Main Shop',
        customerName: 'Credit Customer', paymentMethod: 'Credit', status: returned ? 'Partial return' : 'Posted',
        printAvailable: false, total: 20, currencyCode: 'INR', postedAtUtc: '2026-11-23T06:00:00Z' }],
        total: 1, pageSize: 10, totals: [{ currencyCode: 'INR', total: 20, cash: 0, credit: 20 }], hasMore: false }))
    await t.page.route('**/api/businesses/1/credit-sales/business-invoices/83?*', route =>
      response(route, 200, { id: 83, paymentMethod: 'Credit', total: 20, tendered: 0,
        outstanding: returned ? 10 : 20, creditDueDate: '2026-12-01', currencyCode: 'INR',
        printAvailable: false, postedAtUtc: '2026-11-23T06:00:00Z',
        lines: [{ id: 5, productName: 'Credit Item', unitCode: 'PCS', quantity: 2, unitPrice: 10,
          lineTotal: 20, returnedQuantity: returned ? 1 : 0, remainingQuantity: returned ? 1 : 2 }] }))
    await t.page.route('**/api/businesses/1/credit-sales/business-invoices/83/return-estimate', route =>
      response(route, 200, { receiptId: 83, currencyCode: 'INR', total: 10,
        lines: [{ lineId: 5, amount: 10 }], canPost: true }))
    await t.page.route('**/api/businesses/1/credit-sales/business-invoices/83/returns?*', route =>
      response(route, 200, { items: returned ? [returned] : [], hasMore: false }))
    await t.page.route('**/api/businesses/1/credit-sales/business-invoices/83/returns', route => {
      const body = route.request().postDataJSON()
      assert.equal(body.cashRefundConfirmed, false)
      assert.equal(body.creditAdjustmentConfirmed, true)
      assert.equal(body.expectedRefund, 10)
      writes++
      returned = { id: 88, saleId: 83, requestKey: body.requestKey, total: 10,
        reason: body.reason, postedAtUtc: '2026-11-23T07:00:00Z',
        lines: [{ saleLineId: 5, quantity: 1, amount: 10, restock: true }] }
      return route.abort()
    })
    await t.login()
    await t.page.locator('.app-sidebar .nav-entry').filter({ hasText: 'Sales & Returns' }).first().click()
    await t.page.getByRole('button', { name: 'Receipt #83' }).click()
    const receipt = t.page.getByRole('region', { name: 'Credit invoice' })
    await receipt.getByRole('button', { name: 'Estimate return' }).click()
    const estimate = receipt.getByRole('region', { name: 'Return estimate' })
    await estimate.getByRole('spinbutton', { name: 'Return quantity for Credit Item' }).fill('1')
    await estimate.getByRole('button', { name: 'Calculate estimate' }).click()
    await estimate.getByLabel('Stock disposition — Credit Item').selectOption('restock')
    await estimate.getByLabel('Return reason').fill('Customer returned credit item')
    assert.equal(await estimate.getByRole('region', { name: 'Cash register' }).count(), 0)
    assert.equal(await receipt.getByRole('button', { name: 'Estimate exchange' }).count(), 0)
    await estimate.getByRole('checkbox').check()
    await estimate.getByRole('button', { name: 'Record credit return' }).click()
    const recovery = receipt.getByRole('region', { name: 'Return recovery' })
    await recovery.getByRole('alert').waitFor()
    await recovery.getByRole('button', { name: 'Check posted return' }).click()
    await receipt.getByText(/Return #88 recorded: INR 10.00/).waitFor()
    assert.equal(writes, 1)
    await receipt.getByText(/Outstanding INR 10.00/).waitFor()
    await t.check()
    await t.context.close()
    console.log('PASS unpaid credit return adjusts balance and recovers without cash refund or duplicate posting')
  }

  {
    const t = await scenario('owner-save-failure-retains-input', {
      role: 'Owner', hasProducts: true, ownerPos: true, width: 360, height: 780
    })
    let attempts = 0
    await t.page.route('**/api/businesses/1/billing-settings', async route => {
      if (route.request().method() === 'GET') {
        // Keep the reload in flight long enough to prove the input was restored
        // from the fresh response, not an old form DOM node.
        if (attempts > 0) await new Promise(resolve => setTimeout(resolve, 350))
        return response(route, 200, {
          cashSalesEnabled: true, creditSalesEnabled: false, creditAvailable: false,
          revision: 0, salesPaused: false
        })
      }
      attempts++
      if (attempts === 1)
        return response(route, 409, { code: 'BILLING_SETTINGS_CHANGED', message: 'Billing settings changed. Reload before saving.' })
      return route.abort('connectionreset')
    })
    await t.login()
    await t.page.getByRole('button', { name: 'Open navigation' }).click()
    await t.page.locator('.business-preview-nav').filter({ hasText: 'Business Settings' }).click()
    await t.page.getByRole('tab', { name: 'Billing & Payments' }).click()
    await t.page.locator('#billing-cash-toggle').uncheck()
    await t.page.getByLabel('Reason for changing billing settings')
      .fill('Close register during store reconciliation')
    await t.page.getByRole('button', { name: 'Save billing settings' }).click()
    await t.page.locator('.action-feedback--error').waitFor()
    assert.ok((await t.page.locator('.action-feedback--error').innerText())
      .includes('Billing settings changed. Reload before saving.'))
    assert.equal(await t.page.locator('#billing-cash-toggle').isChecked(), false)
    assert.equal(await t.page.getByLabel('Reason for changing billing settings').inputValue(),
      'Close register during store reconciliation', 'Failed write must preserve form inputs')
    assert.equal(await t.page.getByRole('button', { name: 'Save billing settings' }).isDisabled(), true,
      'Stale settings must be reloaded before another write')
    assert.equal(attempts, 1, 'No automatic retry for failed write')
    assert.ok(await t.page.evaluate(() => document.documentElement.scrollWidth <= 361),
      'Global save popup must not add horizontal overflow at 360px')
    await t.page.getByRole('button', { name: 'Dismiss notification' }).click()
    assert.equal(await t.page.locator('.action-feedback').count(), 0)
    await t.page.getByRole('button', { name: 'Reload settings (reset selection)' }).click()
    await t.page.getByText('Loading saved payment preferences…').waitFor()
    await t.page.locator('#billing-cash-toggle').waitFor()
    await t.page.locator('#billing-cash-toggle').uncheck()
    await t.page.getByRole('button', { name: 'Save billing settings' }).click()
    await t.page.locator('.action-feedback--uncertain').waitFor()
    assert.ok((await t.page.locator('.action-feedback--uncertain').innerText())
      .includes('The action may have completed. Check the record before retrying.'))
    assert.equal(attempts, 2, 'Lost response must not trigger automatic repeated mutation')
    assert.equal(await t.page.getByRole('button', { name: 'Save billing settings' }).isDisabled(), true,
      'Unknown outcome must be reconciled before another write')
    assert.equal(await t.page.locator('#billing-cash-toggle').isChecked(), false)
    assert.equal(await t.page.getByLabel('Reason for changing billing settings').inputValue(),
      'Close register during store reconciliation')
    await t.check()
    await t.context.close()
    console.log('PASS shared save failure/unknown popups, input preservation and mobile layout')
  }

  {
    const t = await scenario('owner-optional-cash-register', {
      role: 'Owner', hasProducts: true, ownerPos: true
    })
    let registerOn = true
    let revision = 0
    let writes = 0
    const settings = () => ({
      cashSalesEnabled: true, cashRegisterEnabled: registerOn, creditSalesEnabled: false,
      creditAvailable: false, revision, salesPaused: false,
      allowProductPriceEditing: false, preventSellingBelowCost: false, enableDiscount: false,
      discountType: 'FixedAmount', maximumDiscountLimit: 0
    })
    await t.page.route('**/api/businesses/1/dashboard', route => response(route, 200, {
      ...dashboard('Owner', true, 0, 1, 1, false, false, true),
      cashPaymentEnabled: true, cashRegisterRequired: registerOn, cashRegisterOpeningEnabled: registerOn
    }))
    await t.page.route('**/api/businesses/1/billing-settings', route => {
      if (route.request().method() === 'GET') return response(route, 200, settings())
      const request = route.request().postDataJSON()
      assert.equal(request.expectedRevision, revision)
      assert.equal(request.cashSalesEnabled, true)
      assert.equal(request.cashRegisterEnabled, false)
      assert.equal(request.creditSalesEnabled, false)
      writes++
      registerOn = false
      revision++
      return response(route, 200, { settings: settings(), unchanged: false })
    })
    await t.page.route('**/api/businesses/1/cash-sales/products*', route => response(route, 200, [{
      id: 451, name: 'Optional Register Item', sku: 'OPTIONAL-451', barcode: null,
      salePrice: 20, available: 5, unitCode: 'PCS'
    }]))
    await t.login()
    await t.page.locator('.business-preview-nav').filter({ hasText: 'Business Settings' }).click()
    await t.page.getByRole('tab', { name: 'Billing & Payments' }).click()
    const toggle = t.page.locator('#billing-register-toggle')
    await toggle.waitFor()
    assert.equal(await toggle.isChecked(), true)
    await toggle.uncheck()
    await t.page.getByLabel('Reason for changing billing settings').fill('Disable optional register management')
    await t.page.getByRole('button', { name: 'Save billing settings' }).click()
    await t.page.getByText('Billing preferences saved.', { exact: false }).waitFor()
    assert.equal(writes, 1)
    assert.equal(await toggle.isChecked(), false)
    assert.equal(await t.page.locator('#billing-cash-toggle').isChecked(), true)
    await t.page.locator('.app-sidebar .nav-entry').filter({ hasText: 'Open POS Checkout' }).click()
    const add = t.page.getByRole('button', { name: /Add Optional Register Item/ })
    await add.waitFor()
    assert.equal(await add.isDisabled(), false)
    await add.click()
    assert.equal(await t.page.getByRole('region', { name: 'Cash register' }).count(), 0)
    assert.equal(await t.page.getByRole('button', { name: 'Pay / Checkout', exact: true }).isDisabled(), false)
    await t.check()
    await t.context.close()
    console.log('PASS Owner cash register OFF setting retains cash billing without opening panel')
  }

  {
    const t = await scenario('owner-pos-return-cart', { role: 'Owner', hasProducts: true, ownerPos: true })
    const invoice = { id: 42, locationId: 1, customerName: 'Sample Customer', customerPhone: '9876543210',
      paymentMethod: 'Cash', paymentStatus: 'Paid', status: 'Posted', total: 100, currencyCode: 'INR',
      postedAtUtc: '2026-11-23T06:00:00Z' }
    const searches = []
    let postedReturn = null
    let posts = 0
    await t.page.route('**/api/businesses/1/dashboard', route => response(route, 200, {
      ...dashboard('Owner', true, 0, 1, 1, false, false, true),
      cashPaymentEnabled: true, cashRegisterRequired: false, cashRegisterOpeningEnabled: false
    }))
    await t.page.route('**/api/businesses/1/cash-sales/products*', route => response(route, 200, [{
      id: 451, name: 'Return Test Item', sku: 'RET-451', barcode: null, salePrice: 50, available: 5, unitCode: 'PCS'
    }]))
    await t.page.route('**/api/businesses/1/cash-sales/business-receipts?*', route => {
      const params = new URL(route.request().url()).searchParams
      // Owner workspace initially loads the all-branch invoice register before POS is opened.
      if (params.get('locationId') === '0' && !params.get('search'))
        return response(route, 200, { items: [], total: 0, pageSize: 10, totals: [], hasMore: false })
      assert.equal(params.get('locationId'), '1')
      assert.equal(params.get('payment'), 'All')
      searches.push(params.get('search'))
      return response(route, 200, { items: [invoice], hasMore: false })
    })
    await t.page.route('**/api/businesses/1/cash-sales/business-receipts/42?*', route =>
      response(route, 200, { ...invoice, businessId: 1, tendered: 100,
        lines: [{ id: 1, productName: 'Return Test Item', unitCode: 'PCS', unitPrice: 50, quantity: 2,
          lineTotal: 100, returnedQuantity: postedReturn ? 1 : 0, remainingQuantity: postedReturn ? 1 : 2,
          returnedAmount: postedReturn ? 50 : 0, remainingAmount: postedReturn ? 50 : 100 }] }))
    await t.page.route('**/api/businesses/1/cash-sales/business-receipts/42/return-estimate', route => {
      assert.deepEqual(route.request().postDataJSON(), { locationId: 1, lines: [{ lineId: 1, quantity: 1 }] })
      return response(route, 200, { receiptId: 42, currencyCode: 'INR', total: 50,
        lines: [{ lineId: 1, quantity: 1, amount: 50, canRestock: true }], canPost: true })
    })
    await t.page.route('**/api/businesses/1/cash-sales/business-receipts/42/returns', route => {
      posts++
      const request = route.request().postDataJSON()
      assert.equal(request.expectedRefund, 50)
      assert.equal(request.cashRefundConfirmed, true)
      assert.deepEqual(request.lines, [{ lineId: 1, quantity: 1, restock: true }])
      postedReturn = { id: 81, saleId: 42, requestKey: request.requestKey, total: 50, reason: request.reason,
        postedAtUtc: '2026-11-23T07:00:00Z', lines: [{ saleLineId: 1, quantity: 1, amount: 50, restock: true }] }
      return route.abort()
    })
    await t.page.route('**/api/businesses/1/cash-sales/business-receipts/42/returns?*', route =>
      response(route, 200, { items: postedReturn ? [postedReturn] : [], hasMore: false }))
    await t.login()
    await t.page.locator('.app-sidebar .nav-entry').filter({ hasText: 'Open POS Checkout' }).click()
    await t.page.getByRole('button', { name: 'Refund / Return', exact: true }).click()
    const lookup = t.page.getByRole('region', { name: 'Original invoice search' })
    const cart = t.page.getByRole('region', { name: 'Return cart' })
    for (const term of ['42', '9876543210', 'Sample Customer']) {
      await lookup.getByLabel('Invoice number, mobile or customer name').fill(term)
      const searched = t.page.waitForResponse(r => r.url().includes('/business-receipts?') &&
        new URL(r.url()).searchParams.get('search') === term)
      await lookup.getByRole('button', { name: 'Search', exact: true }).click()
      await searched
      await lookup.getByRole('button', { name: '#42', exact: true }).waitFor()
    }
    assert.deepEqual(searches, ['42', '9876543210', 'Sample Customer'])
    await lookup.getByRole('button', { name: '#42', exact: true }).click()
    const qty = cart.getByRole('spinbutton', { name: 'Return quantity for Return Test Item' })
    await qty.waitFor()
    assert.equal(await qty.inputValue(), '0')
    await qty.fill('3')
    assert.equal(await cart.getByRole('button', { name: 'Refund / Return', exact: true }).isDisabled(), true)
    await qty.fill('1')
    await cart.getByRole('button', { name: 'Refund / Return', exact: true }).click()
    const settlement = t.page.getByRole('dialog', { name: 'Refund settlement' })
    await settlement.waitFor()
    await settlement.getByLabel('Stock disposition — Return Test Item').selectOption('restock')
    await settlement.getByLabel('Return reason').fill('Customer return')
    await settlement.getByRole('checkbox').check()
    await settlement.getByRole('button', { name: 'Confirm Refund' }).click()
    const recovery = cart.getByRole('region', { name: 'Return recovery' })
    await recovery.getByRole('alert').waitFor()
    assert.equal(await t.page.getByRole('button', { name: 'New Sale', exact: true }).isDisabled(), true)
    await recovery.getByRole('button', { name: 'Check posted return' }).click()
    await cart.getByText('Return #81 recorded: INR 50.00', { exact: true }).waitFor()
    await cart.getByText('Sold: 2 · Returned: 1 · Remaining: 1 PCS', { exact: true }).waitFor()
    assert.equal(posts, 1)
    let exchangePosts = 0
    let savedExchange = null
    await t.page.route('**/api/businesses/1/cash-sales/business-receipts/42?*', route =>
      response(route, 200, { ...invoice, businessId: 1, tendered: 100,
        lines: [{ id: 1, productName: 'Return Test Item', unitCode: 'PCS', unitPrice: 50, quantity: 2,
          lineTotal: 100, returnedQuantity: savedExchange ? 2 : 1, remainingQuantity: savedExchange ? 0 : 1,
          returnedAmount: savedExchange ? 100 : 50, remainingAmount: savedExchange ? 0 : 50 }] }))
    await t.page.route('**/api/businesses/1/cash-sales/business-receipts/42/exchange-estimate', route => {
      const request = route.request().postDataJSON()
      assert.equal(request.locationId, 1)
      assert.deepEqual(request.returns, [{ lineId: 1, quantity: 1, restock: true }])
      assert.deepEqual(request.replacements, [{ productId: 451, quantity: 2, expectedUnitPrice: 50,
        expectedBaseUnitCode: 'PCS', expectedInventoryMode: 'StockManaged' }])
      return response(route, 200, { currencyCode: 'INR', returnTotal: 50, replacementTotal: 100,
        difference: 50, settlement: 'Collect', canPost: true })
    })
    await t.page.route('**/api/businesses/1/cash-sales/business-receipts/42/exchanges', route => {
      exchangePosts++
      const request = route.request().postDataJSON()
      assert.equal(request.expectedSettlement, 50)
      assert.equal(request.settlementConfirmed, true)
      savedExchange = { returnId: 82, originalSaleId: 42, replacementSaleId: 43,
        requestKey: request.requestKey, reason: request.reason, currencyCode: 'INR',
        returnTotal: 50, replacementTotal: 100, difference: 50, settlement: 'Collect' }
      return route.abort()
    })
    await t.page.route('**/api/businesses/1/cash-sales/business-receipts/42/exchanges?*', route => {
      assert.equal(new URL(route.request().url()).searchParams.get('requestKey'), savedExchange.requestKey)
      return response(route, 200, savedExchange)
    })
    await cart.getByRole('button', { name: 'Exchange', exact: true }).click()
    const exchange = cart.getByRole('region', { name: 'Exchange estimate' })
    const exchangeQty = exchange.getByRole('spinbutton', { name: 'Exchange quantity for Return Test Item' })
    assert.equal(await exchangeQty.inputValue(), '0')
    await exchangeQty.fill('1')
    await exchange.getByLabel('Exchange condition for Return Test Item').selectOption('restock')
    await exchange.getByRole('button', { name: 'Add replacement' }).click()
    await t.page.getByRole('dialog', { name: 'Replacement products' }).getByRole('button', { name: /Return Test Item/ }).click()
    await exchange.getByRole('spinbutton', { name: 'Replacement quantity for Return Test Item' }).fill('2')
    await exchange.getByRole('button', { name: 'Calculate exchange' }).click()
    await exchange.getByText('Estimated collection: INR 50.00').waitFor()
    assert.equal(exchangePosts, 0)
    await exchange.getByLabel('Exchange reason').fill('Customer exchange')
    await exchange.getByRole('checkbox').check()
    await exchange.getByRole('button', { name: 'Record exchange' }).click()
    const exchangeRecovery = cart.getByRole('region', { name: 'Exchange recovery' })
    await exchangeRecovery.getByRole('alert').waitFor()
    assert.equal(await t.page.getByRole('button', { name: 'New Sale', exact: true }).isDisabled(), true)
    await exchangeRecovery.getByRole('button', { name: 'Check posted exchange' }).click()
    await cart.getByText('Exchange recorded: Return #82, replacement invoice #43.', { exact: true }).waitFor()
    await cart.getByText('Sold: 2 · Returned: 2 · Remaining: 0 PCS', { exact: true }).waitFor()
    assert.equal(exchangePosts, 1)
    await t.page.getByRole('button', { name: 'New Sale', exact: true }).click()
    await t.page.getByText('Your basket is empty', { exact: true }).waitFor()
    const creditInvoice = { ...invoice, id: 44, paymentMethod: 'Mixed', paymentStatus: 'Partial',
      total: 1000, creditDueDate: '2026-12-31', outstanding: 200 }
    await t.page.route('**/api/businesses/1/cash-sales/business-receipts?*', route =>
      response(route, 200, { items: [creditInvoice], hasMore: false }))
    await t.page.route('**/api/businesses/1/credit-sales/business-invoices/44?*', route =>
      response(route, 200, { ...creditInvoice, businessId: 1, tendered: 300, unifiedRefundAvailable: true,
        lines: [{ id: 4, productName: 'Original mixed item', unitCode: 'PCS', unitPrice: 100, quantity: 10,
          lineTotal: 1000, returnedQuantity: 0, remainingQuantity: 10, returnedAmount: 0, remainingAmount: 1000 }] }))
    let previewPosts = 0
    await t.page.route('**/api/businesses/1/credit-sales/business-invoices/44/exchanges', route => {
      previewPosts++
      return response(route, 409, { message: 'Posting must remain disabled' })
    })
    await t.page.route('**/api/businesses/1/credit-sales/business-invoices/44/exchange-estimate', route => {
      const request = route.request().postDataJSON()
      assert.equal(request.previewPaymentAllocation, true)
      assert.deepEqual(request.returns, [{ lineId: 4, quantity: 5, restock: true }])
      assert.equal(request.replacements[0].quantity, 8)
      return response(route, 200, { currencyCode: 'INR', returnTotal: 500, replacementTotal: 400,
        grossDifference: -100, difference: 100, settlement: 'Collect', canPost: false, previewOnly: true,
        paymentAllocation: { creditAdjustment: 200, appliedToReplacement: 300, collectionAmount: 100, refundAmount: 0,
          minimumCashRefund: 0, maximumCashRefund: 0, canCollectCash: true, canCollectUpi: true, canSettle: true } })
    })
    await t.page.getByRole('button', { name: 'Refund / Return', exact: true }).click()
    await lookup.getByLabel('Invoice number, mobile or customer name').fill('44')
    await lookup.getByRole('button', { name: 'Search', exact: true }).click()
    await lookup.getByRole('button', { name: '#44', exact: true }).click()
    await cart.getByRole('button', { name: 'Exchange', exact: true }).click()
    await exchange.getByRole('spinbutton', { name: 'Exchange quantity for Original mixed item' }).fill('5')
    await exchange.getByLabel('Exchange condition for Original mixed item').selectOption('restock')
    await exchange.getByRole('button', { name: 'Add replacement' }).click()
    await t.page.getByRole('dialog', { name: 'Replacement products' }).getByRole('button', { name: /Return Test Item/ }).click()
    await exchange.getByRole('spinbutton', { name: 'Replacement quantity for Return Test Item' }).fill('8')
    await exchange.getByRole('button', { name: 'Calculate exchange' }).click()
    await exchange.getByText('Estimated collection', { exact: true }).waitFor()
    await exchange.getByText('INR 100.00', { exact: true }).waitFor()
    await exchange.getByText('Credit adjustment', { exact: true }).waitFor()
    assert.equal(await exchange.getByRole('button', { name: 'Record exchange' }).count(), 0)
    assert.equal(previewPosts, 0)
    await t.page.getByRole('button', { name: 'New Sale', exact: true }).click()
    await t.page.getByText('Your basket is empty', { exact: true }).waitFor()
    await t.check()
    await t.context.close()
    console.log('PASS Owner POS invoice search, return binding, quantity guard, refund and exchange recovery (mocked API)')
  }

  {
    const t = await scenario('owner-billing-load-failure-recovery', {
      role: 'Owner', hasProducts: true, ownerPos: true
    })
    let loads = 0
    let loadRecovered = false
    await t.page.route('**/api/businesses/1/billing-settings', route => {
      loads++
      // React StrictMode may issue an initial GET twice. Keep both failed
      // until the user deliberately retries; only then return healthy data.
      if (!loadRecovered) return response(route, 503, { message: 'Billing preferences are unavailable.' })
      return response(route, 200, {
        cashSalesEnabled: true, creditSalesEnabled: false, creditAvailable: false,
        revision: 0, salesPaused: false
      })
    })
    await t.login()
    await t.page.locator('.business-preview-nav').filter({ hasText: 'Business Settings' }).click()
    await t.page.getByRole('tab', { name: 'Billing & Payments' }).click()
    await t.page.getByText('Billing preferences are unavailable.').waitFor()
    assert.equal(await t.page.getByText('Loading saved payment preferences…').count(), 0,
      'A failed GET must not show an infinite loading status')
    loadRecovered = true
    await t.page.getByRole('button', { name: 'Reload settings' }).click()
    await t.page.locator('#billing-cash-toggle').waitFor()
    assert.equal(await t.page.locator('#billing-cash-toggle').isChecked(), true)
    assert.ok(loads >= 2, 'The failed read was retried after the user requested it')
    await t.check()
    await t.context.close()
    console.log('PASS BUS-54 failed settings load stops spinner and has working retry')
  }

  {
    const t = await scenario('pos-register-opening-recovery', { role: 'Cashier', hasProducts: true })
    let opened = null
    let writes = 0
    let reads = 0
    await t.page.route('**/api/businesses/1/dashboard', route => response(route, 200, {
      ...dashboard('Cashier', true, 0, 1, 1, false, false, false), cashRegisterOpeningEnabled: true
    }))
    await t.page.route('**/api/businesses/1/cash-register/current?*', route => {
      reads++
      assert.equal(new URL(route.request().url()).searchParams.get('locationId'), '1')
      return response(route, 200, { currencyCode: 'INR', canOpen: !opened, session: opened })
    })
    await t.page.route('**/api/businesses/1/cash-register/open', route => {
      writes++
      const request = route.request().postDataJSON()
      assert.equal(request.openingCash, 2000)
      assert.equal(request.locationId, 1)
      assert.match(request.requestKey, /^[0-9a-f]{32}$/)
      opened = { ...request, id: 93, actorUserId: 10, currencyCode: 'INR',
        openedAtUtc: '2026-11-26T09:00:00Z', closedAtUtc: null }
      return route.abort()
    })
    await t.login()
    const register = t.page.getByRole('region', { name: 'Cash register' })
    const openShift = register.getByRole('button', { name: 'Open Shift' })
    await openShift.waitFor()
    assert.equal(await openShift.isDisabled(), true)
    await register.getByLabel('Opening cash (INR)', { exact: true }).fill('-1')
    assert.equal(await openShift.isDisabled(), true)
    await register.getByLabel('Opening cash (INR)', { exact: true }).fill('2000')
    await openShift.click()
    await register.getByRole('alert').waitFor()
    await register.getByRole('button', { name: 'Check shift status' }).click()
    await register.getByText('Shift #93 open · Opening cash INR 2000.00').waitFor()
    assert.equal(await register.getByRole('button', { name: 'Retry same opening' }).count(), 0)
    assert.equal(writes, 1, 'Lookup recovery cannot create a second opening')
    assert.ok(reads >= 2)
    await t.check()
    await t.context.close()
    console.log('PASS register opening and lost-response lookup recovery')
  }

  {
    const t = await scenario('pos-register-opening-closed-recovery', { role: 'Cashier', hasProducts: true })
    let original = null
    let writes = 0
    await t.page.route('**/api/businesses/1/dashboard', route => response(route, 200, {
      ...dashboard('Cashier', true, 0, 1, 1, false, false, false), cashRegisterOpeningEnabled: true
    }))
    await t.page.route('**/api/businesses/1/cash-register/current?*', route =>
      response(route, 200, { currencyCode: 'INR', canOpen: true, session: null }))
    await t.page.route('**/api/businesses/1/cash-register/open', route => {
      const request = route.request().postDataJSON()
      writes++
      if (writes === 1) {
        original = request
        return route.abort()
      }
      assert.deepEqual(request, original)
      return response(route, 200, { ...original, id: 94, actorUserId: 10, currencyCode: 'INR',
        openedAtUtc: '2026-11-26T09:00:00Z', closedAtUtc: '2026-11-26T11:00:00Z' })
    })
    await t.login()
    const register = t.page.getByRole('region', { name: 'Cash register' })
    await register.getByLabel('Opening cash (INR)', { exact: true }).fill('2000')
    await register.getByRole('button', { name: 'Open Shift' }).click()
    await register.getByRole('alert').waitFor()
    await t.page.reload()
    await register.getByRole('button', { name: 'Retry same opening' }).click()
    await register.getByText('The saved opening belongs to closed shift #94.', { exact: false }).waitFor()
    await register.getByRole('button', { name: 'Open Shift' }).waitFor()
    assert.equal(await register.getByRole('button', { name: 'Open Shift' }).isDisabled(), true)
    assert.equal(await register.getByRole('button', { name: 'Retry same opening' }).count(), 0)
    assert.equal(await t.page.evaluate(() => sessionStorage.getItem('cash-register-opening:10:1:1')), null)
    assert.equal(writes, 2, 'Only the original opening may be replayed')
    await t.check()
    await t.context.close()
    console.log('PASS lost opening confirmation after shift closure clears only verified original recovery')
  }

  {
    const t = await scenario('pos-register-opening-different-shift-recovery', { role: 'Cashier', hasProducts: true })
    let original = null
    let newer = null
    let writes = 0
    let lookupAvailable = false
    await t.page.route('**/api/businesses/1/dashboard', route => response(route, 200, {
      ...dashboard('Cashier', true, 0, 1, 1, false, false, false), cashRegisterOpeningEnabled: true
    }))
    await t.page.route('**/api/businesses/1/cash-register/current?*', route =>
      response(route, 200, { currencyCode: 'INR', canOpen: !newer, session: newer }))
    await t.page.route('**/api/businesses/1/cash-register/open', route => {
      writes++
      original = route.request().postDataJSON()
      newer = { ...original, requestKey: 'f'.repeat(32), openingCash: 3000, id: 96,
        actorUserId: 10, currencyCode: 'INR', openedAtUtc: '2026-11-26T12:00:00Z', closedAtUtc: null }
      return route.abort()
    })
    await t.page.route('**/api/businesses/1/cash-register/opening?*', route => {
      const params = new URL(route.request().url()).searchParams
      assert.equal(params.get('locationId'), '1')
      assert.equal(params.get('requestKey'), original.requestKey)
      if (!lookupAvailable) return response(route, 404, { message: 'Not recorded' })
      return response(route, 200, { ...original, id: 95, actorUserId: 10, currencyCode: 'INR',
        openedAtUtc: '2026-11-26T09:00:00Z', closedAtUtc: '2026-11-26T11:00:00Z' })
    })
    await t.login()
    const register = t.page.getByRole('region', { name: 'Cash register' })
    await register.getByLabel('Opening cash (INR)', { exact: true }).fill('2000')
    await register.getByRole('button', { name: 'Open Shift' }).click()
    await register.getByRole('alert').waitFor()
    await t.page.reload()
    await register.getByText(/The original opening could not be verified/).waitFor()
    assert.equal(await register.getByRole('button', { name: 'Retry same opening' }).isDisabled(), true)
    assert.ok(await t.page.evaluate(() => sessionStorage.getItem('cash-register-opening:10:1:1')))
    lookupAvailable = true
    await register.getByRole('button', { name: 'Check shift status' }).click()
    await register.getByText('Saved opening verified in closed shift #95. The current shift is separate.').waitFor()
    await register.getByText('Shift #96 open · Opening cash INR 3000.00').waitFor()
    assert.equal(await register.getByRole('button', { name: 'Retry same opening' }).count(), 0)
    assert.equal(await t.page.evaluate(() => sessionStorage.getItem('cash-register-opening:10:1:1')), null)
    assert.equal(writes, 1, 'Historical reconciliation must never post a new opening')
    await t.check()
    await t.context.close()
    console.log('PASS historical opening recovery with another active shift uses read-only verification')
  }

  {
    const t = await scenario('pos-register-required-recovery', { role: 'Cashier', hasProducts: true })
    let session = null
    let openingWrites = 0
    let saleWrites = 0
    let originalRequest
    await t.page.route('**/api/businesses/1/dashboard', route => response(route, 200, {
      ...dashboard('Cashier', true), cashRegisterOpeningEnabled: true, cashRegisterRequired: true
    }))
    await t.page.route('**/api/businesses/1/cash-sales/products*', route => response(route, 200, [{
      id: 401, name: 'Register Item', sku: 'REGISTER-401', barcode: null,
      salePrice: 25, available: 3, unitCode: 'PCS'
    }]))
    await t.page.route('**/api/businesses/1/cash-register/current?*', route =>
      response(route, 200, { currencyCode: 'INR', canOpen: !session, session }))
    await t.page.route('**/api/businesses/1/cash-register/open', route => {
      openingWrites++
      session = { ...route.request().postDataJSON(), id: 90 + openingWrites, actorUserId: 10,
        currencyCode: 'INR', openedAtUtc: '2026-11-26T09:00:00Z', closedAtUtc: null }
      return response(route, 200, session)
    })
    await t.page.route('**/api/businesses/1/cash-sales/receipt?*', route => {
      assert.equal(new URL(route.request().url()).searchParams.get('requestKey'), originalRequest.requestKey)
      return response(route, 404, {})
    })
    await t.page.route('**/api/businesses/1/cash-sales', route => {
      saleWrites++
      const request = route.request().postDataJSON()
      if (saleWrites === 1) {
        originalRequest = request
        // Simulate a concurrent register state change after preflight.
        session = null
        return response(route, 409, { code: 'REGISTER_REQUIRED', message: 'Open your register.' })
      }
      assert.deepEqual(request, originalRequest)
      assert.ok(session)
      return response(route, 200, { id: 501, businessId: 1, locationId: request.locationId, requestKey: request.requestKey, paymentMethod: 'Cash', customerId: request.customerId, total: 25, tendered: 25, currencyCode: 'INR',
        printAvailable: false, postedAtUtc: '2026-11-26T09:05:00Z',
        lines: [{ id: 502, productName: 'Register Item', unitPrice: 25, quantity: 1 }] })
    })
    await t.login()
    await t.page.getByRole('button', { name: /Add Register Item/ }).click()
    const pay = t.page.getByRole('button', { name: /Pay \/ Checkout/ })
    await pay.click()
    await t.page.getByText('Open your cash register before taking payment.', { exact: true }).waitFor()
    assert.equal(await t.page.getByRole('dialog', { name: 'Complete Payment' }).count(), 0)
    assert.equal(saleWrites, 0)
    const register = t.page.getByRole('region', { name: 'Cash register' })
    await register.getByLabel('Opening cash (INR)').fill('100')
    await register.getByRole('button', { name: 'Open Shift' }).click()
    await register.getByText('Shift #91 open · Opening cash INR 100.00').waitFor()
    await pay.click()
    await t.page.getByRole('dialog', { name: 'Complete Payment' }).waitFor()
    await t.page.getByLabel('Cash received').fill('25')
    await t.page.getByRole('button', { name: 'Save Only' }).click()
    const recovery = t.page.getByRole('region', { name: 'Pending sale recovery' })
    await recovery.getByText('No posted receipt found for this sale.').waitFor()
    const retry = recovery.getByRole('button', { name: 'Record original request' })
    await retry.click()
    await t.page.getByText('Open your cash register before retrying. Do not collect cash again.', { exact: true }).waitFor()
    assert.equal(saleWrites, 1)
    await recovery.getByLabel('Opening cash (INR)').fill('100')
    await recovery.getByRole('button', { name: 'Open Shift' }).click()
    await recovery.getByText('Shift #92 open · Opening cash INR 100.00').waitFor()
    await retry.click()
    await t.page.getByRole('button', { name: 'New sale' }).waitFor()
    assert.equal(saleWrites, 2)
    assert.equal(openingWrites, 2)
    await t.check()
    await t.context.close()
    console.log('PASS register pre-payment check and same-key recovery after register rejection')
  }

  {
    const t = await scenario('pos-safe-barcode', { role: 'Cashier', hasProducts: true })
    const first = { id: 401, name: 'Scan Item', sku: 'SCAN-401', barcode: '900001',
      salePrice: 25, available: 3, unitCode: 'PCS' }
    const other = { id: 402, name: 'Other Item', sku: '900001', barcode: null,
      salePrice: 50, available: 5, unitCode: 'PCS' }
    const canonical = { id: 403, name: 'Canonical Item', sku: 'SCAN-403', barcode: '08901234567890',
      salePrice: 20, available: 5, unitCode: 'PCS' }
    const aliasCollision = { id: 404, name: 'Alias Collision', sku: '8901234567890', barcode: null,
      salePrice: 30, available: 5, unitCode: 'PCS' }
    let aliasAmbiguous = false
    let releaseLookup
    const lookupGate = new Promise(resolve => { releaseLookup = resolve })
    let releaseAmbiguous
    const ambiguousGate = new Promise(resolve => { releaseAmbiguous = resolve })
    const exactRequests = []
    await t.page.route('**/api/businesses/1/cash-sales/products*', async route => {
      const params = new URL(route.request().url()).searchParams
      const term = params.get('search') ?? ''
      if (params.get('exact') === 'true') {
        exactRequests.push(term)
        if (term === 'SCAN-401') {
          await lookupGate
          return response(route, 200, [first])
        }
        if (term === '8901234567890')
          return response(route, 200, aliasAmbiguous ? [canonical, aliasCollision] : [canonical])
        if (term === '900001') await ambiguousGate
      }
      return response(route, 200, [first, other])
    })
    await t.login()
    await t.page.getByRole('button', { name: /Add Scan Item/ }).waitFor()
    const search = t.page.locator('#pos-product-search')
    await search.fill('SCAN-401')
    await search.press('Enter')
    try {
      await t.page.getByText('Checking…', { exact: true }).waitFor()
      assert.equal(await t.page.locator('#pos-location').count(), 0, 'A single assigned store cannot change during scan')
      assert.equal(await t.page.getByRole('button', { name: 'Exit POS' }).isDisabled(), true)
      assert.equal(await t.page.getByRole('button', { name: /Pay \/ Checkout/ }).isDisabled(), true)
    } finally { releaseLookup() }
    const qty = t.page.getByRole('spinbutton', { name: 'Quantity of Scan Item' })
    await qty.waitFor()
    assert.equal(await qty.inputValue(), '1')
    await search.fill('900001')
    await search.press('Enter')
    try {
      await t.page.getByText('Checking…', { exact: true }).waitFor()
      assert.equal(await qty.isDisabled(), true)
      assert.equal(await t.page.getByRole('button', { name: 'Remove Scan Item' }).isDisabled(), true)
      assert.equal(await t.page.getByRole('button', { name: /Pay \/ Checkout/ }).isDisabled(), true)
    } finally { releaseAmbiguous() }
    await t.page.getByRole('alert').getByText('This code matches multiple products. Select the correct product card.').waitFor()
    assert.equal(await qty.inputValue(), '1')
    assert.equal(await t.page.getByRole('spinbutton', { name: 'Quantity of Other Item' }).count(), 0)
    await search.fill('8901234567890')
    await search.press('Enter')
    const canonicalQty = t.page.getByRole('spinbutton', { name: 'Quantity of Canonical Item' })
    await canonicalQty.waitFor()
    assert.equal(await canonicalQty.inputValue(), '1')
    aliasAmbiguous = true
    await search.fill('8901234567890')
    await search.press('Enter')
    await t.page.getByRole('alert').getByText('This code matches multiple products. Select the correct product card.').waitFor()
    assert.equal(await canonicalQty.inputValue(), '1')
    assert.equal(await t.page.getByRole('spinbutton', { name: 'Quantity of Alias Collision' }).count(), 0)
    assert.deepEqual(exactRequests, ['SCAN-401', '900001', '8901234567890', '8901234567890'])
    await t.check()
    await t.context.close()
    console.log('PASS POS barcode verifies current location and refuses ambiguous product codes')
  }

  {
    // Draft payment badges must come from the joined server record, not
    // only from the first page of the independent payment-request register.
    const t = await scenario('super-admin-billing-status-and-pagination', { role: 'Platform' })
    const requestPages = [], capturePages = []
    let draftReads = 0, planReads = 0
    await t.page.route('**/api/platform/plans', route => {
      planReads++
      return response(route, 200, { items: [], unknownPlanAssignments: 0 })
    })
    await t.page.route('**/api/platform/billing/drafts?*', route => {
      draftReads++
      return response(route, 200, {
        items: [{
          id: 7, businessId: 11, businessName: 'Paid Retail', publishedPlanVersionId: 5,
          planCode: 'STARTER', billingCycle: 'Monthly', periodStartDate: '2026-11-01',
          periodEndDate: '2026-12-01', currencyCode: 'INR', amount: 1099,
          createdAtUtc: '2026-11-01T00:00:00Z', status: 'Draft',
          paymentRequestId: 900, paymentStatus: 'Captured'
        }, {
          id: 8, businessId: 11, businessName: 'Paid Retail', publishedPlanVersionId: 5,
          planCode: 'STARTER', billingCycle: 'Monthly', periodStartDate: '2026-12-01',
          periodEndDate: '2027-01-01', currencyCode: 'INR', amount: 1099,
          createdAtUtc: '2026-11-01T00:00:00Z', status: 'Draft',
          paymentRequestId: null, paymentStatus: null
        }], total: 2, page: 1, pageSize: 20
      })
    })
    await t.page.route('**/api/platform/billing/payment-requests?*', route => {
      const page = Number(new URL(route.request().url()).searchParams.get('page') ?? '1')
      requestPages.push(page)
      return response(route, 200, {
        // Request #900 is not in the first page, so the first page cannot be
        // used to decide whether billing draft #7 has already been prepared.
        items: page === 1 ? Array.from({ length: 20 }, (_, i) => ({
          id: 100 + i, billingDraftId: 50 + i, businessId: 12,
          businessName: 'Other Retail', currencyCode: 'INR', amount: 100,
          status: 'AwaitingGateway'
        })) : [{
          id: 900, billingDraftId: 7, businessId: 11,
          businessName: 'Paid Retail', currencyCode: 'INR', amount: 1099,
          status: 'Captured'
        }],
        total: 21, page, pageSize: 20
      })
    })
    await t.page.route('**/api/platform/billing/reconciliation?*', route => {
      const page = Number(new URL(route.request().url()).searchParams.get('page') ?? '1')
      capturePages.push(page)
      return response(route, 200, {
        items: [{ id: page, paymentRequestId: 900,
          providerPaymentId: 'pay_test_verified', businessId: 11,
          businessName: 'Paid Retail', amount: 1099, currencyCode: 'INR',
          refundedAmount: 0, netAmount: 1099, activationStatus: 'Activated' }],
        total: 21, page, pageSize: 20, unresolvedOrders: []
      })
    })
    await t.login()
    await t.page.locator('.platform-shell .app-sidebar .nav-entry')
      .filter({ hasText: 'Plans & Billing' }).click()
    await t.page.getByRole('heading', { name: 'Plans & Billing' }).waitFor()
    await t.page.getByRole('heading', { name: 'Subscription Plans' }).waitFor()
    await t.page.getByText('0 plan types', { exact: true }).waitFor()
    assert.equal(planReads, 1)
    await t.page.getByRole('tab', { name: 'Billing Drafts' }).click()
    await t.page.getByRole('heading', { name: 'Billing Draft History' }).waitFor()
    await t.page.getByText('Captured — verified').waitFor()
    await t.page.getByText('Request #900').waitFor()
    const capturedDraft = t.page.getByRole('row').filter({ hasText: 'Captured — verified' })
    assert.equal(await capturedDraft.getByRole('button', { name: 'Prepare Payment' }).count(),
      0, 'Existing captured draft may never expose a duplicate payment preparation action')
    assert.equal(requestPages.length, 0, 'Hidden payment requests must not load')
    assert.equal(capturePages.length, 0, 'Hidden reconciliation must not load')
    const historyLayout = () => t.page.locator('h2').filter({ hasText: 'Billing Draft History' }).evaluate(el => {
      const rect = el.closest('section').getBoundingClientRect()
      return { width: rect.width, height: rect.height, scrollHeight: document.documentElement.scrollHeight }
    })
    const before = await historyLayout()
    await t.page.getByRole('button', { name: 'Prepare Payment', exact: true }).click()
    const modal = t.page.getByRole('dialog', { name: 'Prepare Payment Request for Draft #8' })
    await modal.waitFor()
    assert.deepEqual(await historyLayout(), before, 'Payment preparation must not expand billing history')
    await modal.getByLabel('Reason').fill('Discard this reason')
    await t.page.keyboard.press('Escape')
    await modal.waitFor({ state: 'hidden' })
    await t.page.getByRole('button', { name: 'Prepare Payment', exact: true }).click()
    assert.equal(await modal.getByLabel('Reason').inputValue(), '')
    let attemptedPreparation = 0
    await t.page.route('**/api/platform/billing/drafts/8/payment-requests', route => {
      assert.equal(route.request().method(), 'POST')
      const body = route.request().postDataJSON()
      assert.equal(body.reason, 'Approved payment preparation')
      assert.ok(body.requestKey)
      attemptedPreparation++
      return response(route, 409, { message: 'Payment preparation rejected.' })
    })
    await modal.getByLabel('Reason').fill('Approved payment preparation')
    await modal.getByRole('button', { name: 'Confirm Preparation' }).click()
    await modal.getByRole('alert').getByText('Payment preparation rejected.').waitFor()
    assert.equal(await modal.getByLabel('Reason').inputValue(), 'Approved payment preparation')
    assert.equal(attemptedPreparation, 1)
    assert.deepEqual(await historyLayout(), before, 'Rejected preparation must preserve register layout')
    await modal.getByRole('button', { name: 'Cancel' }).click()
    await modal.waitFor({ state: 'hidden' })
    await t.page.getByRole('button', { name: 'Payment Requests', exact: true }).click()
    await t.page.getByText('21 payment requests · Page 1').waitFor()
    assert.equal(capturePages.length, 0)
    await t.page.getByRole('button', { name: 'Next requests' }).click()
    await t.page.getByText('21 payment requests · Page 2').waitFor()
    assert.deepEqual(requestPages.slice(-2), [1, 2])
    await t.page.getByRole('button', { name: 'Reconciliation', exact: true }).click()
    await t.page.getByText('Page 1.', { exact: false }).waitFor()
    await t.page.getByRole('button', { name: 'Next captures' }).click()
    await t.page.getByText('Page 2.', { exact: false }).waitFor()
    assert.deepEqual(capturePages, [1, 2])
    assert.deepEqual(requestPages, [1, 2])
    assert.equal(draftReads, 1, 'Paging payment and capture registers must not reload draft history')
    assert.equal(planReads, 1, 'Billing operations must not reload the hidden plan catalog')
    await t.screenshot('SA-billing-captured-status-pagination')
    await t.check()
    await t.context.close()
    console.log('PASS billing paid status and independent payment/reconciliation pagination')
  }

  {
    const t = await scenario('super-admin-simple-subscription-payment', { role: 'Platform' })
    const business = { id: 42, name: 'Collection Retail', ownerEmail: 'owner@example.test',
      typeName: 'Retail', countryCode: 'IN', currencyCode: 'INR', timeZoneId: 'Asia/Kolkata',
      locationCount: 1, primaryLocationName: 'Main Shop', planCode: 'STARTER',
      subscriptionStatus: 'Trial', accessStatus: 'Trial', trialEndsAtUtc: null }
    const records = [], writes = [], prepared = new Map()
    let cashAttempts = 0, receipts = 0, hiddenReads = 0
    await t.page.route('**/api/platform/business-type-controls', route =>
      response(route, 200, [{ id: 1, code: 'RETAIL', name: 'Retail' }]))
    await t.page.route('**/api/platform/businesses?*', route =>
      response(route, 200, { items: [business], total: 1, page: 1, pageSize: 20 }))
    await t.page.route('**/api/platform/businesses/42', route => response(route, 200, business))
    await t.page.route('**/api/platform/plans', route =>
      response(route, 200, { items: [], unknownPlanAssignments: 0 }))
    await t.page.route('**/api/platform/billing/businesses/42/preview?*', route => {
      const query = new URL(route.request().url()).searchParams
      const start = query.get('periodStartDate')
      assert.equal(query.get('cycle'), 'Monthly')
      const end = new Date(start + 'T00:00:00Z')
      end.setUTCMonth(end.getUTCMonth() + 1)
      return response(route, 200, {
        businessId: 42, businessName: business.name, planCode: 'STARTER',
        publishedPlanVersionId: 5, version: 2, billingCycle: 'Monthly',
        periodStartDate: start, periodEndDate: end.toISOString().slice(0, 10),
        currencyCode: 'INR', amount: 1099
      })
    })
    await t.page.route('**/api/platform/billing/drafts?*', route =>
      response(route, 200, { items: records.slice().reverse(), total: records.length, page: 1, pageSize: 20 }))
    await t.page.route('**/api/platform/billing/payment-requests?*', route => {
      hiddenReads++
      return response(route, 200, { items: [], total: 0, page: 1, pageSize: 20 })
    })
    await t.page.route('**/api/platform/billing/reconciliation?*', route => {
      hiddenReads++
      return response(route, 200, { items: [], total: 0, page: 1, pageSize: 20, unresolvedOrders: [] })
    })
    await t.page.route('**/api/platform/billing/drafts', route => {
      const input = route.request().postDataJSON()
      assert.equal(input.businessId, 42)
      assert.equal(input.expectedPlanVersionId, 5)
      assert.ok(input.requestKey)
      writes.push(['draft', input.requestKey])
      const existing = records.find(row => row.requestKey === input.requestKey)
      if (existing) return response(route, 200, { id: existing.id, alreadyExists: true })
      const id = records.length + 10
      const end = new Date(input.periodStartDate + 'T00:00:00Z')
      end.setUTCMonth(end.getUTCMonth() + 1)
      records.push({ ...input, id, businessName: business.name, planCode: 'STARTER',
        publishedPlanVersionId: 5, periodEndDate: end.toISOString().slice(0, 10),
        amount: 1099, currencyCode: 'INR', createdAtUtc: new Date().toISOString(),
        status: 'Draft', paymentRequestId: null, paymentStatus: null })
      return response(route, 201, { id, alreadyExists: false })
    })
    await t.page.route('**/api/platform/billing/drafts/*/payment-requests', route => {
      const draftId = Number(new URL(route.request().url()).pathname.split('/').at(-2))
      const input = route.request().postDataJSON()
      const row = records.find(item => item.id === draftId)
      assert.equal(input.requestKey, row.requestKey)
      writes.push(['prepare', input.requestKey])
      const existing = prepared.get(draftId)
      if (existing) return response(route, 200, { id: existing, status: row.paymentStatus, alreadyExists: true })
      const id = draftId + 100
      prepared.set(draftId, id)
      row.paymentRequestId = id
      row.paymentStatus = 'AwaitingGateway'
      return response(route, 201, { id, status: row.paymentStatus, alreadyExists: false })
    })
    await t.page.route('**/api/platform/billing/payment-requests/*/record-cash', route => {
      const id = Number(new URL(route.request().url()).pathname.split('/').at(-2))
      const input = route.request().postDataJSON()
      const row = records.find(item => item.paymentRequestId === id)
      assert.ok(row)
      assert.equal(input.amount, 1099)
      assert.equal(input.receiptReference, 'CASH-QA-001')
      cashAttempts++
      writes.push(['cash', row.requestKey])
      if (row.paymentStatus === 'CashCaptured')
        return response(route, 200, { id: 501, status: 'CashCaptured', alreadyExists: true })
      row.paymentStatus = 'CashCaptured'
      receipts++
      // Simulate a committed receipt whose response was lost.
      return response(route, 503, { message: 'Temporary receipt response outage.' })
    })
    await t.login()
    await t.page.locator('.platform-shell .app-sidebar').getByRole('button', { name: 'Businesses', exact: true }).click()
    await t.page.getByRole('button', { name: 'View details for Collection Retail' }).click()
    await t.page.getByRole('button', { name: 'Prepare subscription payment' }).click()
    await t.page.getByRole('heading', { name: 'Subscription Payment', exact: true }).waitFor()
    async function review(start, mode) {
      await t.page.locator('#billing-period').fill(start)
      await t.page.getByRole('button', { name: 'Continue', exact: true }).click()
      const dialog = t.page.getByRole('dialog', { name: 'Subscription Payment — Collection Retail' })
      await dialog.waitFor()
      await dialog.getByLabel('Payment method').selectOption(mode)
      assert.equal(writes.length, mode === 'cash' ? 0 : mode === 'online' ? 6 : 8)
      await dialog.getByLabel('Reason', { exact: true }).fill('Verify simplified subscription collection')
      return dialog
    }
    const cash = await review('2026-12-01', 'cash')
    const confirm = cash.getByRole('button', { name: 'Confirm Cash Received' })
    assert.ok(await confirm.isDisabled())
    await cash.getByLabel('Cash receipt reference').fill('CASH-QA-001')
    await confirm.click()
    await cash.getByRole('alert').getByText(/Temporary receipt response outage/).waitFor()
    assert.ok(await cash.getByLabel('Payment method').isDisabled())
    await confirm.click()
    await cash.waitFor({ state: 'hidden' })
    await t.page.getByText('Cash receipt #501 recorded. Cash received — recorded.', { exact: true }).waitFor()
    assert.equal(records.length, 1)
    assert.equal(prepared.size, 1)
    assert.equal(receipts, 1)
    assert.equal(cashAttempts, 2)
    assert.equal(new Set(writes.map(entry => entry[1])).size, 1)
    const online = await review('2027-01-01', 'online')
    await online.getByRole('button', { name: 'Prepare Online Payment' }).click()
    await online.waitFor({ state: 'hidden' })
    await t.page.getByText(/Payment request #111 — Awaiting checkout/).waitFor()
    assert.equal(records.length, 2)
    assert.equal(prepared.size, 2)
    assert.equal(cashAttempts, 2)
    const draft = await review('2027-02-01', 'draft')
    await draft.getByRole('button', { name: 'Confirm Draft' }).click()
    await draft.waitFor({ state: 'hidden' })
    await t.page.getByText('Billing draft #12 saved. No payment or invoice posted.', { exact: true }).waitFor()
    assert.equal(records.length, 3)
    assert.equal(prepared.size, 2)
    assert.equal(receipts, 1)
    assert.equal(hiddenReads, 0)
    assert.deepEqual(writes.map(entry => entry[0]),
      ['draft', 'prepare', 'cash', 'draft', 'prepare', 'cash', 'draft', 'prepare', 'draft'])
    await t.check()
    await t.context.close()
    console.log('PASS simplified cash retry, online preparation and draft-only subscription browser workflows')
  }

  {
    const t = await scenario('super-admin-edit-all-five-plans', { role: 'Platform' })
    const plans = ['Starter', 'Growth', 'Professional', 'Business', 'Enterprise'].map(name => ({
      code: name.toUpperCase(), name, isPublic: name !== 'Enterprise', assignedBusinesses: 0,
      pricingConfigured: false, draft: null, published: null
    }))
    const writes = []
    await t.page.route('**/api/platform/plans', route =>
      response(route, 200, { items: plans, unknownPlanAssignments: 0 }))
    await t.page.route('**/api/platform/plans/*/draft', route => {
      const code = new URL(route.request().url()).pathname.split('/').at(-2)
      const plan = plans.find(item => item.code === code)
      const input = route.request().postDataJSON()
      assert.equal(input.expectedRevision, plan.draft?.revision ?? 0)
      plan.draft = { id: plans.indexOf(plan) + 1, revision: input.expectedRevision + 1,
        ...input, updatedAtUtc: new Date().toISOString() }
      writes.push(code)
      return response(route, 200, { code, revision: plan.draft.revision, auditId: writes.length })
    })
    await t.login()
    await t.page.locator('.platform-shell .app-sidebar .nav-entry')
      .filter({ hasText: 'Plans & Billing' }).click()
    for (const plan of plans) {
      await t.page.getByRole('button', { name: `Edit ${plan.name} plan`, exact: true }).click()
      await t.page.getByRole('heading', { name: `${plan.name} — Draft Configuration` }).waitFor()
      const save = t.page.getByRole('button', { name: 'Save Draft', exact: true })
      assert.ok(await save.isDisabled(), 'Audit reason required')
      await t.page.locator('#draft-currency').fill('INR')
      await t.page.locator('#monthlyPrice').fill('123')
      await t.page.locator('#quarterlyPrice').fill('350')
      await t.page.locator('#yearlyPrice').fill('1200')
      await t.page.locator('#maxLocations').fill('2')
      await t.page.locator('#maxUsers').fill('5')
      await t.page.locator('#maxProducts').fill('1000')
      await t.page.locator('#draft-reason').fill('Verify existing draft edit workflow')
      await save.click()
      await t.page.getByRole('row').filter({ hasText: plan.code }).getByText('Draft v1', { exact: true }).waitFor()
      await t.page.getByRole('button', { name: `Edit ${plan.name} plan`, exact: true }).click()
      assert.equal(await t.page.locator('#monthlyPrice').inputValue(), '123')
      await t.page.getByRole('button', { name: 'Cancel', exact: true }).click()
    }
    assert.deepEqual(writes, plans.map(plan => plan.code))
    const publishWrites = []
    await t.page.route('**/api/platform/plans/STARTER/publish', route => {
      const input = route.request().postDataJSON()
      assert.equal(input.expectedDraftRevision, 2)
      assert.equal(input.expectedPublishedVersion, 0)
      publishWrites.push(input)
      plans[0].published = { ...plans[0].draft, version: 1, sourceDraftRevision: 2 }
      plans[0].pricingConfigured = true
      return response(route, 200, { version: 1, auditId: 100 })
    })
    await t.page.getByRole('button', { name: 'Edit Starter plan', exact: true }).click()
    const review = t.page.getByRole('button', { name: 'Save & Review Publish', exact: true })
    await t.page.locator('#monthlyPrice').fill('0')
    await t.page.locator('#draft-reason').fill('Verify publication review workflow')
    assert.ok(await review.isDisabled(), 'Zero price cannot be published')
    await t.page.locator('#monthlyPrice').fill('125')
    await review.click()
    await t.page.getByRole('heading', { name: 'Publish Starter — Version 1' }).waitFor()
    assert.equal(publishWrites.length, 0, 'Review must not publish automatically')
    await t.page.locator('#publish-reason').fill('Approve verified subscription terms')
    await t.page.getByRole('button', { name: 'Confirm Catalog Publication' }).click()
    await t.page.getByRole('row').filter({ hasText: 'STARTER' }).getByText('Version 1', { exact: true }).waitFor()
    assert.equal(publishWrites.length, 1)
    await t.check()
    await t.context.close()
    console.log('PASS existing draft editing for all five plans, including Enterprise')
  }

  {
    const t = await scenario('pos-rescan-edited-price', { role: 'Cashier', hasProducts: true })
    const item = { id: 451, name: 'Rescan Item', sku: 'RESCAN-451', barcode: '451003', salePrice: 100, available: 10, unitCode: 'PCS' }
    await t.page.route('**/api/businesses/1/cash-sales/products?*', route => response(route, 200, [item]))
    await t.page.route('**/api/businesses/1/cash-sales/pricing?*', route => response(route, 200, {
      pricingRevision: 1, allowProductPriceEditing: true, enableDiscount: false, requiresQuote: false
    }))
    await t.login()
    await t.page.getByRole('button', { name: /Add Rescan Item/ }).click()
    const price = t.page.getByLabel('Selling price · Rescan Item', { exact: true })
    await price.fill('90')
    const search = t.page.locator('#pos-product-search')
    await search.fill('451003')
    await search.press('Enter')
    await t.page.waitForFunction(() => document.querySelector('input[aria-label="Quantity of Rescan Item"]')?.value === '2')
    assert.equal(await price.inputValue(), '90')
    assert.match(await t.page.locator('.pos-total-row').innerText(), /₹180\.00/)
    item.salePrice = 110
    await search.fill('451003')
    await search.press('Enter')
    await t.page.getByRole('alert').getByText('Product or price changed. Remove the affected item and select it again.').waitFor()
    assert.equal(await t.page.getByRole('button', { name: 'Pay / Checkout', exact: true }).isDisabled(), true)
    assert.equal(await t.page.getByRole('spinbutton', { name: 'Quantity of Rescan Item', exact: true }).inputValue(), '2')
    await t.check()
    await t.context.close()
    console.log('PASS POS rescan preserves edited price and blocks changed catalog price')
  }

  {
    const t = await scenario('pos-pricing-outage-recovery', { role: 'Cashier', hasProducts: true })
    // Keep the outage active through StrictMode mount/replayed GETs until explicit recovery.
    let settingsUnavailable = true
    let settingsCalls = 0
    let quoteCalls = 0
    const item = { id: 451, name: 'Pricing Recovery Item', sku: 'REC-451',
      barcode: '451002', salePrice: 25, available: 5, unitCode: 'PCS' }
    await t.page.route('**/api/businesses/1/cash-sales/products*', route => response(route, 200, [item]))
    await t.page.route('**/api/businesses/1/cash-sales/pricing?*', route => {
      settingsCalls++
      return settingsUnavailable ? response(route, 503, {}) : response(route, 200, {
        pricingRevision: 1, allowProductPriceEditing: false, enableDiscount: true, requiresQuote: true
      })
    })
    await t.page.route('**/api/businesses/1/cash-sales/pricing-quote', route => {
      quoteCalls++
      assert.equal(route.request().postDataJSON().pricingRevision, 1)
      return quoteCalls === 1 ? response(route, 409, { message: 'Temporary pricing conflict.' })
        : quoteCalls === 2 ? response(route, 200, { maximumDiscount: null })
        : response(route, 200, { maximumDiscount: 25 })
    })
    await t.login()
    await t.page.getByRole('button', { name: /Add Pricing Recovery Item/ }).click()
    const pay = t.page.getByRole('button', { name: 'Pay / Checkout', exact: true })
    const hold = t.page.getByRole('button', { name: 'Hold bill', exact: true })
    await t.page.getByText('Unable to load pricing settings (HTTP 503).', { exact: false }).waitFor()
    assert.equal(await pay.isDisabled(), true)
    assert.equal(await hold.isDisabled(), true)
    const initialSettingsCalls = settingsCalls
    assert.ok(initialSettingsCalls >= 1)
    settingsUnavailable = false
    await t.page.getByRole('button', { name: 'Refresh pricing' }).click()
    await t.page.getByText('Temporary pricing conflict.', { exact: false }).waitFor()
    assert.equal(await pay.isDisabled(), true)
    assert.equal(await hold.isDisabled(), true)
    await t.page.getByRole('button', { name: 'Refresh pricing' }).click()
    await t.page.getByText('Pricing quote response is invalid. Refresh pricing before continuing.', { exact: false }).waitFor()
    assert.equal(await pay.isDisabled(), true)
    assert.equal(await hold.isDisabled(), true)
    await t.page.getByRole('button', { name: 'Refresh pricing' }).click()
    await t.page.waitForFunction(() => document.querySelector('.pos-record-button')?.disabled === false)
    assert.equal(await hold.isDisabled(), false)
    assert.equal(await t.page.getByRole('spinbutton', { name: 'Quantity of Pricing Recovery Item' }).inputValue(), '1')
    assert.match(await t.page.locator('.pos-total-row').innerText(), /₹25\.00/)
    assert.equal(settingsCalls, initialSettingsCalls + 3)
    assert.equal(quoteCalls, 3)
    const discount = t.page.getByLabel('Discount amount', { exact: true })
    await discount.fill('25')
    await t.page.getByText('A held bill must have a positive total.', { exact: true }).waitFor()
    assert.equal(await hold.isDisabled(), true)
    assert.equal(await pay.isDisabled(), false, 'Existing zero-total checkout policy is unchanged')
    await discount.fill('24.99')
    assert.equal(await hold.isDisabled(), false)
    console.log('PASS fully discounted draft is blocked without changing checkout eligibility')
    const holdRequests = []
    await t.page.route('**/api/businesses/1/held-bills', route => {
      const body = route.request().postDataJSON()
      holdRequests.push(body)
      if (holdRequests.length === 1) return route.abort('connectionreset')
      return response(route, 200, { id: 901, locationId: body.locationId, requestKey: body.requestKey,
        status: 'Held', total: 0.01, items: body.items, discountAmount: body.discountAmount })
    })
    await hold.click()
    await t.page.getByRole('region', { name: 'Held bill recovery' }).getByRole('button', { name: 'Retry held bill operation' }).waitFor()
    const snapshot = await t.page.evaluate(() => JSON.parse(sessionStorage.getItem('held-bill:10:1')))
    assert.equal(snapshot.active.discountAmount, 24.99, 'Recovery copy must retain the discount')
    assert.equal(snapshot.operation.discountAmount, 24.99)
    await t.page.reload()
    const retry = t.page.getByRole('button', { name: 'Retry held bill operation' })
    await retry.click()
    await t.page.getByText('Bill held. Ready for a new sale.', { exact: true }).waitFor()
    assert.equal(holdRequests.length, 2)
    assert.deepEqual(holdRequests[1], holdRequests[0], 'Reload must replay the original discounted hold')
    assert.equal(await t.page.evaluate(() => sessionStorage.getItem('held-bill:10:1')), null)
    console.log('PASS discounted held bill preserves recovery snapshot and same-key reload retry')
    await t.check()
    await t.context.close()
    console.log('PASS POS pricing service failure and same-revision quote retry preserve basket and fail closed')
  }

  {
    const t = await scenario('pos-keyboard-shortcuts', { role: 'Cashier', hasProducts: true })
    const item = { id: 451, name: 'Keyboard Item', sku: 'KEY-451', barcode: '451001',
      salePrice: 25, available: 5, unitCode: 'PCS' }
    let posts = 0
    await t.page.route('**/api/businesses/1/cash-sales/products*', route => response(route, 200, [item]))
    await t.page.route('**/api/businesses/1/cash-sales', route => {
      posts++
      return response(route, 500, { message: 'Unexpected sale posting' })
    })
    await t.login()
    const product = t.page.getByRole('button', { name: /Add Keyboard Item/ })
    await product.waitFor()
    await t.page.getByRole('button', { name: 'List', exact: true }).click()
    assert.equal(await t.page.locator('.pos-products-list').count(), 1)
    await t.page.getByRole('button', { name: 'Grid', exact: true }).click()
    assert.equal(await t.page.locator('.pos-products-list').count(), 0)
    assert.equal(await t.page.getByRole('button', { name: 'New customer', exact: true }).count(), 0)
    const search = t.page.locator('#pos-product-search')
    const pay = t.page.getByRole('button', { name: /Pay \/ Checkout/ })
    await t.page.keyboard.press('F9')
    assert.equal(await pay.isDisabled(), true)
    assert.equal(await t.page.getByRole('dialog').count(), 0)
    await product.focus()
    await t.page.keyboard.press('F2')
    assert.equal(await search.evaluate(el => el === document.activeElement), true)
    await t.page.keyboard.press('F4')
    const customerSearch = t.page.locator('#pos-customer-search')
    await customerSearch.waitFor()
    assert.equal(await customerSearch.evaluate(el => el === document.activeElement), true)
    await t.page.getByRole('dialog', { name: 'Search customers' }).waitFor()
    await t.page.keyboard.press('Escape')
    await t.page.getByRole('dialog', { name: 'Search customers' }).waitFor({ state: 'hidden' })
    await t.page.getByRole('button', { name: 'Search items', exact: true }).click()
    const itemDialog = t.page.getByRole('dialog', { name: 'Search items' })
    await itemDialog.getByRole('columnheader', { name: 'Available stock' }).waitFor()
    await itemDialog.getByRole('columnheader', { name: 'Sale price' }).waitFor()
    await itemDialog.getByRole('button', { name: /Keyboard Item/ }).waitFor()
    await itemDialog.getByRole('searchbox').press('ArrowDown')
    await t.page.keyboard.press('Enter')
    await itemDialog.waitFor({ state: 'hidden' })
    const keyboardQuantity = t.page.getByRole('spinbutton', { name: 'Quantity of Keyboard Item' })
    await keyboardQuantity.waitFor()
    const originalViewport = t.page.viewportSize()
    for (const width of [360, 768, 1024, 1366]) {
      await t.page.setViewportSize({ width, height: 820 })
      assert.ok(await t.page.evaluate(() => document.documentElement.scrollWidth) <= width + 1, 'POS must fit viewport ' + width)
      const quantityBox = await keyboardQuantity.boundingBox()
      assert.ok(quantityBox && quantityBox.width >= 25 && quantityBox.height >= 32, 'Quantity input must remain usable at ' + width)
      assert.ok(await pay.isVisible(), 'Checkout must remain available at ' + width)
      const alignment = await product.evaluate(card => {
        const root = document.documentElement
        const original = root.dir
        try {
          return ['ltr', 'rtl'].map(dir => {
            root.dir = dir
            const tile = card.getBoundingClientRect()
            const plus = card.querySelector('.pos-product-plus').getBoundingClientRect()
            const stock = card.querySelector('.pos-product-bottom > span').getBoundingClientRect()
            return {
              dir,
              endGap: dir === 'ltr' ? tile.right - plus.right : plus.left - tile.left,
              overlap: Math.min(plus.right, stock.right) - Math.max(plus.left, stock.left) > 1 &&
                Math.min(plus.bottom, stock.bottom) - Math.max(plus.top, stock.top) > 1
            }
          })
        } finally { root.dir = original }
      })
      for (const item of alignment) {
        assert.ok(item.endGap >= 7 && item.endGap <= 10, 'Product add icon must align at inline end: ' + item.dir + ' ' + width)
        assert.equal(item.overlap, false, 'Product add icon must not cover stock text: ' + item.dir + ' ' + width)
      }
    }
    if (originalViewport) await t.page.setViewportSize(originalViewport)
    await keyboardQuantity.click()
    await t.page.keyboard.type('2')
    assert.equal(await keyboardQuantity.inputValue(), '2', 'Click selects the current quantity for replacement')
    assert.match(await t.page.locator('.pos-total-row').innerText(), /₹50\.00/)
    await t.page.getByRole('button', { name: 'Decrease quantity of Keyboard Item' }).focus()
    await t.page.keyboard.press('Tab')
    assert.equal(await keyboardQuantity.evaluate(el => el === document.activeElement), true)
    await t.page.keyboard.type('1')
    assert.equal(await keyboardQuantity.inputValue(), '1', 'Tab selects the current quantity for replacement')
    assert.match(await t.page.locator('.pos-total-row').innerText(), /₹25\.00/)
    await t.page.keyboard.press('F9')
    const dialog = t.page.getByRole('dialog', { name: 'Complete Payment' })
    await dialog.waitFor()
    const cash = t.page.getByLabel('Cash received')
    await t.page.waitForFunction(() => document.activeElement?.id === 'pos-cash-received')
    assert.equal(Number(await cash.inputValue()), 25, 'Cash defaults to exact payable amount')
    await t.page.keyboard.type('30')
    assert.equal(Number(await cash.inputValue()), 30, 'Typing replaces the selected default cash amount')
    await cash.click()
    await t.page.keyboard.type('24')
    assert.equal(Number(await cash.inputValue()), 24, 'Click selects all cash digits for replacement')
    await t.page.keyboard.press('F2')
    await t.page.keyboard.press('F4')
    await t.page.keyboard.press('F9')
    assert.equal(await cash.evaluate(el => el === document.activeElement), true)
    assert.equal(posts, 0)
    await dialog.getByRole('button', { name: 'Exact amount', exact: true }).click()
    assert.equal(Number(await cash.inputValue()), 25)
    await cash.fill('24')
    await dialog.getByText('Remaining amount', { exact: true }).waitFor()
    assert.equal(await dialog.getByRole('button', { name: 'Save Only' }).isDisabled(), true)
    await t.page.keyboard.press('Escape')
    await dialog.waitFor({ state: 'hidden' })
    assert.equal(await pay.evaluate(el => el === document.activeElement), true)
    assert.equal(await t.page.getByRole('spinbutton', { name: 'Quantity of Keyboard Item' }).inputValue(), '1')
    assert.equal(posts, 0)
    await t.check()
    await t.context.close()
    console.log('PASS POS keyboard shortcuts preserve checkout validation and modal focus')
  }

  for (const mode of ['checkout', 'blocked-print', 'save-only', 'recover', 'review', 'out-of-stock', 'recover-review', 'mismatched-receipt']) {
    const recover = mode === 'recover'
    const recoveringReview = mode === 'recover-review'
    const t = await scenario('pos-fractional-' + mode, {
      role: 'Cashier', hasProducts: true
    })
    if (['checkout', 'blocked-print', 'save-only'].includes(mode)) await t.page.route('**/api/businesses/1/dashboard', route => response(route, 200, {
      ...dashboard('Cashier', true), receiptAutoOpen: true
    }))
    let posted = null
    let posts = 0
    let originalRequest
    let recoveryReads = 0
    const receipt = {
      printAvailable: true,
      id: 501, total: 10, tendered: 10, currencyCode: 'INR',
      postedAtUtc: '2026-11-23T06:00:00Z',
      lines: [{ id: 502, productName: 'Loose Rice', unitPrice: 80, quantity: 0.125 }]
    }
    await t.page.route('**/api/businesses/1/cash-sales/receipt?*', route => {
      assert.equal(new URL(route.request().url()).searchParams.get('requestKey'), originalRequest.requestKey)
      recoveryReads++
      if (mode === 'mismatched-receipt') {
        return response(route, 200, { ...receipt, businessId: 1, locationId: originalRequest.locationId,
          requestKey: recoveryReads === 1 ? 'wrong-key' : originalRequest.requestKey,
          paymentMethod: 'Cash', customerId: originalRequest.customerId })
      }
      return posts === 1 ? response(route, 404, {}) : response(route, 200, { ...receipt, businessId: 1,
        locationId: originalRequest.locationId, requestKey: originalRequest.requestKey, paymentMethod: 'Cash', customerId: originalRequest.customerId })
    })
    await t.page.route('**/api/businesses/1/cash-sales/products*', route => {
      const term = new URL(route.request().url()).searchParams.get('search') ?? ''
      if (mode === 'out-of-stock' && posts > 0) return response(route, 200, [])
      return response(route, 200, term && !'Loose Rice'.toLowerCase().includes(term.toLowerCase())
        ? [] : [{
          id: 91, name: 'Loose Rice', sku: 'RICE-KG', barcode: null,
          salePrice: (mode === 'review' || recoveringReview) && posts > 0 ? 96 : 80,
          available: (mode === 'review' || recoveringReview) && posts > 0 ? 0.25 : 0.625, unitCode: 'KG'
        }])
    })
    await t.page.route('**/api/businesses/1/cash-sales', route => {
      if (route.request().method() !== 'POST')
        return response(route, 404, { message: 'Unexpected cash sale route' })
      posted = route.request().postDataJSON()
      posts++
      if (mode === 'out-of-stock') return response(route, 400, {
        code: 'CASH_SALE_BASKET_CHANGED', productId: 91,
        message: 'Insufficient stock for Loose Rice at this location.'
      })
      if (mode === 'review') {
        if (posts === 1) {
          originalRequest = posted
          return response(route, 400, {
            code: 'CASH_SALE_BASKET_CHANGED',
            productId: 91,
            message: 'Product or price changed. Remove and select the affected item again.'
          })
        }
        return response(route, 200, {
          ...receipt, businessId: 1, locationId: posted.locationId, requestKey: posted.requestKey, paymentMethod: 'Cash', customerId: posted.customerId, total: 24, tendered: 30,
          lines: [{ id: 502, productName: 'Loose Rice', unitPrice: 96, quantity: 0.25 }]
        })
      }
      if (recoveringReview) {
        if (posts === 1) {
          originalRequest = posted
          return route.abort('connectionreset')
        }
        if (posts === 2) {
          assert.deepEqual(posted, originalRequest)
          return response(route, 400, {
            code: 'CASH_SALE_BASKET_CHANGED', productId: 91,
            message: 'Product or price changed. Remove and select the affected item again.'
          })
        }
        return response(route, 200, {
          ...receipt, businessId: 1, locationId: posted.locationId, requestKey: posted.requestKey, paymentMethod: 'Cash', customerId: posted.customerId, total: 24, tendered: 30,
          lines: [{ id: 502, productName: 'Loose Rice', unitPrice: 96, quantity: 0.25 }]
        })
      }
      if (recover) {
        if (posts === 1) {
          originalRequest = posted
          return route.abort('connectionreset')
        }
        assert.deepEqual(posted, originalRequest)
        return response(route, 403, { message: 'Retry could not be authorized.' })
      }
      if (mode === 'mismatched-receipt') {
        originalRequest = posted
        return response(route, 200, { ...receipt, businessId: 1, locationId: posted.locationId,
          requestKey: 'wrong-key', paymentMethod: 'Cash', customerId: posted.customerId })
      }
      return response(route, 200, { ...receipt, businessId: 1, locationId: posted.locationId,
        requestKey: posted.requestKey, paymentMethod: 'Cash', customerId: posted.customerId })
    })
    await t.login()
    await t.page.locator('.pos-checkout').waitFor()
    await t.page.getByRole('button', { name: /Add Loose Rice/ }).waitFor()
    await t.page.getByRole('button', { name: /Add Loose Rice/ }).click()
    const kgQuantity = t.page.getByRole('spinbutton', { name: 'Quantity of Loose Rice' })
    assert.equal(await t.page.getByRole('button', { name: 'Print receipt' }).count(), 0)
    assert.equal(await kgQuantity.inputValue(), '0.625',
      'Adding limited-stock KG uses the exact available fractional quantity')
    await t.page.getByRole('button', { name: 'Decrease quantity of Loose Rice' }).click()
    assert.equal(await kgQuantity.inputValue(), '0.525',
      'Minus on a fractional unit must reduce quantity, not be disabled')
    await t.page.getByRole('button', { name: 'Increase quantity of Loose Rice' }).click()
    assert.equal(await kgQuantity.inputValue(), '0.625',
      'Plus can restore a fractional amount without exceeding available stock')
    assert.equal(await t.page.getByRole('button', { name: 'Increase quantity of Loose Rice' })
      .isDisabled(), true, 'Plus must not exceed stock')

    await t.page.locator('#pos-product-search').fill('not-in-catalog')
    await t.page.getByText('No products to display').waitFor()
    await kgQuantity.fill('0.900')
    await t.page.getByRole('alert').getByText('Only 0.625 KG available at this location.').waitFor()
    assert.equal(await kgQuantity.inputValue(), '0.625',
      'Filtered searches must not bypass the basket stock limit')
    await kgQuantity.fill('0.125')
    assert.equal(await kgQuantity.inputValue(), '0.125')
    await t.page.getByRole('button', { name: /Pay \/ Checkout/ }).click()
    await t.page.getByRole('dialog', { name: 'Complete Payment' }).waitFor()
    await t.page.getByLabel('Cash received').fill('10')
    if (mode === 'checkout') {
      await t.context.route('**/api/businesses/1/cash-sales/receipts/501/pdf?*', route =>
        route.fulfill({ status: 200, contentType: 'text/plain', body: 'Synthetic RDLC PDF endpoint' }))
      const popupPromise = t.page.waitForEvent('popup')
      await t.page.getByRole('button', { name: 'Save & Print' }).click()
      const popup = await popupPromise
      await popup.waitForURL('**/cash-sales/receipts/501/pdf?locationId=1')
      await popup.close()
    } else if (mode === 'blocked-print') {
      await t.page.evaluate(() => { window.open = () => null })
      await t.page.getByRole('button', { name: 'Save & Print' }).click()
      await t.page.getByText('Sale saved. Use Print receipt to open the PDF.').waitFor()
    } else {
      await t.page.getByRole('button', { name: 'Save Only' }).click()
    }
    if (mode === 'mismatched-receipt') {
      await t.page.getByText('Receipt status could not be verified. Do not create another sale.', { exact: true }).waitFor()
      assert.equal(await t.page.getByRole('heading', { name: 'Cash receipt #501' }).count(), 0)
      assert.equal(await t.page.getByRole('button', { name: 'Record original request' }).count(), 0)
      await t.page.getByRole('button', { name: 'Check status again' }).click()
      await t.page.getByRole('heading', { name: 'Cash receipt #501' }).waitFor()
      assert.equal(posts, 1, 'Mismatched confirmation recovery must not post again')
      await t.check()
      await t.context.close()
      console.log('PASS POS rejects mismatched cash confirmation and recovers the original receipt without another sale')
      continue
    }
    if (mode === 'out-of-stock') {
      await t.page.getByRole('alert').getByText(/Insufficient stock for Loose Rice/).waitFor()
      await t.page.getByText('Review required. Remove this item and select it again.').waitFor()
      assert.equal(await kgQuantity.inputValue(), '0.125')
      assert.equal(await t.page.getByRole('button', { name: /Pay \/ Checkout/ }).isDisabled(), true)
      await t.page.getByRole('button', { name: 'Remove Loose Rice' }).click()
      await t.page.getByText('No products to display').waitFor()
      assert.equal(await t.page.getByRole('button', { name: /Add Loose Rice/ }).count(), 0)
      assert.equal(posts, 1)
      await t.check()
      await t.context.close()
      console.log('PASS POS-17 out-of-stock line cannot be repurchased from the refreshed catalog')
      continue
    }
    if (mode === 'review') {
      await t.page.getByRole('alert').getByText(/Product or price changed/).waitFor()
      await t.page.getByRole('dialog').waitFor({ state: 'hidden' })
      assert.equal(await kgQuantity.inputValue(), '0.125')
      assert.equal(posts, 1)
      await t.page.getByText('Review required. Remove this item and select it again.').waitFor()
      assert.equal(await t.page.getByRole('button', { name: /Pay \/ Checkout/ }).isDisabled(), true)
      await t.page.getByRole('button', { name: 'Remove Loose Rice' }).click()
      await t.page.getByRole('button', { name: /Add Loose Rice/ }).click()
      assert.equal(await kgQuantity.inputValue(), '0.25')
      const repricedLine = t.page.locator('.pos-basket-line').filter({ hasText: 'Loose Rice' })
      await repricedLine.locator('.pos-line-price').getByText('₹96.00', { exact: true }).waitFor()
      await repricedLine.locator('.pos-line-unit').getByText('KG', { exact: true }).waitFor()
      await t.page.getByText('₹24.00', { exact: true }).first().waitFor()
      await t.page.getByRole('button', { name: /Pay \/ Checkout/ }).click()
      assert.equal(Number(await t.page.getByLabel('Cash received').inputValue()), 24, 'Repriced cart defaults to the new payable amount')
      await t.page.getByLabel('Cash received').fill('30')
      await t.page.getByRole('button', { name: 'Save Only' }).click()
      await t.page.getByRole('heading', { name: 'Cash receipt #501' }).waitFor()
      const receiptView = t.page.getByRole('region', { name: 'Cash receipt' })
      await receiptView.getByText(/Total INR 24\.00/).waitFor()
      assert.equal(posts, 2)
      assert.notEqual(posted.requestKey, originalRequest.requestKey)
      assert.equal(posted.lines[0].quantity, 0.25)
      assert.equal(posted.lines[0].expectedUnitPrice, 96)
      assert.equal(posted.tendered, 30)
      await t.check()
      await t.context.close()
      console.log('PASS POS-17 changed price returns to the preserved basket for review')
      continue
    }
    if (recoveringReview) {
      await t.page.getByRole('button', { name: 'Record original request' }).click()
      await t.page.getByRole('alert').getByText(/Product or price changed/).waitFor()
      await t.page.getByText('Review required. Remove this item and select it again.').waitFor()
      assert.equal(await t.page.getByRole('button', { name: /Pay \/ Checkout/ }).isDisabled(), true)
      await t.page.getByRole('button', { name: 'Remove Loose Rice' }).click()
      await t.page.getByRole('button', { name: /Add Loose Rice/ }).click()
      assert.equal(await kgQuantity.inputValue(), '0.25')
      await t.page.getByRole('button', { name: /Pay \/ Checkout/ }).click()
      await t.page.getByLabel('Cash received').fill('30')
      await t.page.getByRole('button', { name: 'Save Only' }).click()
      await t.page.getByRole('heading', { name: 'Cash receipt #501' }).waitFor()
      assert.equal(posts, 3)
      assert.notEqual(posted.requestKey, originalRequest.requestKey)
      assert.equal(posted.lines[0].expectedUnitPrice, 96)
      await t.check()
      await t.context.close()
      console.log('PASS POS-07 rejected recovery returns to editable basket with a new key')
      continue
    }
    if (recover) {
      const retry = t.page.getByRole('button', { name: 'Record original request' })
      await retry.waitFor()
      const previousReads = recoveryReads
      await t.page.getByRole('button', { name: 'Check status again' }).click()
      await retry.waitFor()
      assert.equal(recoveryReads, previousReads + 1, 'Manual status check performs one receipt lookup')
      assert.equal(posts, 1, 'Checking status must never post another sale')
      await retry.click()
    }
    await t.page.getByRole('heading', { name: 'Cash receipt #501' }).waitFor()
    assert.equal(posts, recover ? 2 : 1)
    if (mode === 'blocked-print' || mode === 'save-only') {
      assert.equal(t.context.pages().length, 1)
      assert.equal(await t.page.getByText('Sale saved. Use Print receipt to open the PDF.').count(),
        mode === 'blocked-print' ? 1 : 0)
    }
    assert.equal(posted.lines.length, 1)
    assert.equal(posted.lines[0].productId, 91)
    assert.equal(posted.lines[0].quantity, 0.125)
    assert.equal(posted.tendered, 10)
    const printReceipt = t.page.getByRole('link', { name: 'Print receipt' })
    await printReceipt.waitFor()
    assert.equal(await printReceipt.getAttribute('href'), '/api/businesses/1/cash-sales/receipts/501/pdf?locationId=1')
    assert.equal(await printReceipt.getAttribute('target'), '_blank')
    assert.equal(posts, recover ? 2 : 1)
    await t.page.getByRole('button', { name: 'New sale', exact: true }).click()
    await t.page.getByText('Your basket is empty', { exact: true }).waitFor()
    assert.equal(await printReceipt.count(), 0)
    if (mode === 'checkout') {
      await t.page.route('**/api/businesses/1/cash-sales/receipts/501?*', route => {
        assert.equal(new URL(route.request().url()).searchParams.get('locationId'), '1')
        return response(route, 200, receipt)
      })
      await t.page.getByRole('button', { name: /Add Loose Rice/ }).click()
      assert.equal(await t.page.getByLabel('Receipt number').count(), 0,
        'Receipt lookup stays inside the compact history view')
      await t.page.getByRole('button', { name: 'Receipt history' }).click()
      await t.page.getByLabel('Receipt number').fill('501')
      await t.page.getByRole('button', { name: 'Find receipt' }).click()
      await t.page.getByRole('heading', { name: 'Cash receipt #501' }).waitFor()
      assert.equal(await printReceipt.getAttribute('href'), '/api/businesses/1/cash-sales/receipts/501/pdf?locationId=1')
      await t.page.getByRole('button', { name: 'Back to checkout' }).click()
      assert.equal(await kgQuantity.inputValue(), '0.625')
      await t.page.getByRole('button', { name: 'Back to products' }).click()
      assert.equal(await t.page.getByLabel('Receipt number').count(), 0,
        'Closing history restores the product catalogue')
      await t.page.route('**/api/businesses/1/cash-sales/receipts?*', route => {
        const params = new URL(route.request().url()).searchParams
        assert.equal(params.get('locationId'), '1')
        const newest = params.get('page') === '1'
        return response(route, 200, { items: [newest ? { ...receipt, id: 503 } : receipt], hasMore: newest })
      })
      await t.page.getByRole('button', { name: 'Receipt history' }).click()
      const history = t.page.getByRole('region', { name: 'Cash receipt history' })
      await history.getByRole('button', { name: 'Receipt #503' }).waitFor()
      await history.getByRole('button', { name: 'Next' }).click()
      await history.getByRole('button', { name: 'Receipt #501' }).click()
      await t.page.getByRole('heading', { name: 'Cash receipt #501' }).waitFor()
      await t.page.getByRole('button', { name: 'Back to checkout' }).click()
      assert.equal(await kgQuantity.inputValue(), '0.625')
      assert.equal(posts, 1)
    }
    await t.check()
    await t.context.close()
    console.log(recover ? 'PASS POS-07 preserves the original pending request after a denied retry' :
      'PASS POS sells fractional KG in base units with currency rounding')
  }

  {
    const t = await scenario('pos-alternate-unit-selection', { role: 'Cashier', hasProducts: true })
    let salePosts = 0
    await t.page.route('**/api/businesses/1/cash-sales/products*', route => response(route, 200, [
      { id: 401, name: 'Packed Water', sku: 'WATER', barcode: '12345', salePrice: 10,
        available: 30, unitCode: 'PCS', conversions: [
          { unitId: 41, unitCode: 'BOX', factor: 12, salePrice: 120 },
          { unitId: 42, unitCode: 'CARTON', factor: 48, salePrice: 480 }
        ] }
    ]))
    await t.page.route('**/api/businesses/1/cash-sales', route => {
      if (route.request().method() !== 'POST') return response(route, 404, {})
      const request = route.request().postDataJSON()
      salePosts++
      assert.equal(request.tendered, 290)
      assert.equal(request.lines.length, 2)
      assert.equal(request.lines[1].productId, 401)
      assert.equal(request.lines[1].unitId, undefined)
      assert.equal(request.lines[1].quantity, 5)
      const line = request.lines[0]
      assert.equal(line.productId, 401)
      assert.equal(line.unitId, 41)
      assert.equal(line.expectedFactor, 12)
      assert.equal(line.expectedBaseUnitCode, 'PCS')
      assert.equal(line.expectedUnitPrice, 120)
      assert.equal(line.quantity, 2)
      return response(route, 200, { id: 701, businessId: 1, locationId: request.locationId, requestKey: request.requestKey, paymentMethod: 'Cash', customerId: request.customerId, total: 290, tendered: 290, currencyCode: 'INR',
        postedAtUtc: '2026-11-25T04:00:00Z',
        lines: [{ id: 702, productName: 'Packed Water', unitCode: 'BOX', quantity: 2, unitPrice: 120, lineTotal: 240 }, { id: 703, productName: 'Packed Water', unitCode: 'PCS', quantity: 5, unitPrice: 10, lineTotal: 50 }] })
    })
    await t.login()
    await t.page.getByRole('button', { name: /Add Packed Water/ }).click()
    const unit = t.page.getByLabel('Sale unit for Packed Water')
    await unit.selectOption('42')
    assert.equal(await unit.inputValue(), '0')
    await unit.selectOption('41')
    await t.page.getByText('12 PCS stock', { exact: true }).waitFor()
    assert.match(await t.page.locator('.pos-total-row').innerText(), /₹120\.00/)
    await t.page.getByRole('button', { name: 'Increase quantity of Packed Water' }).click()
    await t.page.getByText('24 PCS stock', { exact: true }).waitFor()
    assert.equal(await t.page.getByRole('button', { name: 'Increase quantity of Packed Water' }).isDisabled(), true)
    assert.match(await t.page.locator('.pos-total-row').innerText(), /₹240\.00/)
    const viewport = t.page.viewportSize()
    for (const width of [360, 390, 768, 1024, 1366, 1536, 1920]) {
      await t.page.setViewportSize({ width, height: 800 })
      assert.ok(await t.page.evaluate(() => document.documentElement.scrollWidth) <= width + 1)
      assert.equal(await t.page.getByRole('button', { name: 'View Cart' }).isVisible(), width <= 930)
      if (width <= 930) await t.page.getByRole('button', { name: 'View Cart' }).click()
      await t.screenshot('POS-unit-selection-' + width)
    }
    await t.page.setViewportSize(viewport)
    await t.page.getByRole('button', { name: /Add Packed Water/ }).click()
    const baseLine = t.page.locator('.pos-basket-line').filter({ has: t.page.getByLabel('Sale unit for Packed Water') }).nth(1)
    await baseLine.locator('input[type=number]').fill('5')
    assert.match(await t.page.locator('.pos-total-row').innerText(), /₹290\.00/)
    await t.page.getByRole('button', { name: /Pay \/ Checkout/ }).click()
    await t.page.getByLabel('Cash received').fill('290')
    await t.page.getByRole('button', { name: 'Save Only' }).click()
    await t.page.getByRole('heading', { name: 'Cash receipt #701' }).waitFor()
    assert.equal(salePosts, 1)
    await t.check()
    await t.context.close()
    console.log('PASS POS alternate unit selection and base stock limit')
  }

  {
    const t = await scenario('pos-zero-value-fractional-line', {
      role: 'Cashier', hasProducts: true
    })
    let salePosts = 0
    await t.page.route('**/api/businesses/1/cash-sales/products*', route => response(route, 200, [
      { id: 301, name: 'Regular Item', sku: 'REG-301', barcode: null,
        salePrice: 2, available: 3, unitCode: 'PCS' },
      { id: 302, name: 'Tiny Item', sku: 'TINY-302', barcode: null,
        salePrice: 0.50, available: 3, unitCode: 'KG' },
      { id: 303, name: 'High Price Item', sku: 'HIGH-303', barcode: null,
        salePrice: 9999999999.03, available: 1, unitCode: 'PCS' }
    ]))
    await t.page.route('**/api/businesses/1/cash-sales', route => {
      if (route.request().method() !== 'POST') return response(route, 404, {})
      salePosts++
      const sent = route.request().postDataJSON()
      assert.equal(sent.tendered, 2.15)
      assert.equal(sent.lines.length, 2)
      assert.equal(sent.lines.find(line => line.productId === 302).quantity, 0.29)
      return response(route, 200, {
        id: 601, businessId: 1, locationId: sent.locationId, requestKey: sent.requestKey, paymentMethod: 'Cash', customerId: sent.customerId, total: 2.15, tendered: 2.15, currencyCode: 'INR',
        postedAtUtc: '2026-11-24T05:00:00Z',
        lines: [
          { id: 602, productName: 'Regular Item', unitPrice: 2, quantity: 1 },
          { id: 603, productName: 'Tiny Item', unitPrice: 0.50, quantity: 0.29, lineTotal: 0.15 }
        ]
      })
    })
    await t.login()
    await t.page.getByRole('button', { name: /Add High Price Item/ }).click()
    assert.match(await t.page.locator('.pos-total-row').innerText(), /₹9999999999\.03/)
    await t.page.getByRole('button', { name: /Pay \/ Checkout/ }).click()
    await t.page.getByLabel('Cash received').fill('9999999999.04')
    const highDialog = t.page.getByRole('dialog')
    await highDialog.locator('.pos-dialog-change').getByText('INR 0.01', { exact: true }).waitFor()
    assert.equal(await highDialog.getByRole('button', { name: 'Save Only' }).isEnabled(), true)
    await highDialog.getByRole('button', { name: 'Back to Cart' }).click()
    await t.page.getByRole('button', { name: 'Remove High Price Item' }).click()
    await t.page.getByRole('button', { name: /Add Regular Item/ }).click()
    await t.page.getByRole('button', { name: /Add Tiny Item/ }).click()
    const tinyQuantity = t.page.getByRole('spinbutton', { name: 'Quantity of Tiny Item' })
    await tinyQuantity.fill('0.001')
    await t.page.getByText(/A product line rounds to ₹0\.00/).waitFor()
    assert.equal(await t.page.getByRole('button', { name: /Pay \/ Checkout/ }).isDisabled(), true,
      'Non-zero basket must still reject a product whose line rounds to zero')
    assert.match(await t.page.locator('.pos-total-row').innerText(), /₹2\.00/)
    assert.equal(salePosts, 0)
    await tinyQuantity.fill('0.010')
    assert.equal(await t.page.getByText(/A product line rounds to ₹0\.00/).count(), 0)
    assert.match(await t.page.locator('.pos-total-row').innerText(), /₹2\.01/)
    await tinyQuantity.fill('0.290')
    assert.match(await t.page.locator('.pos-total-row').innerText(), /₹2\.15/)
    const tinyLine = t.page.locator('.pos-basket-line').filter({ hasText: 'Tiny Item' })
    assert.equal(await tinyLine.locator('.pos-line-amount').innerText(), '₹0.15')
    await t.page.getByRole('button', { name: /Pay \/ Checkout/ }).click()
    const dialog = t.page.getByRole('dialog')
    await dialog.getByText('INR 2.15', { exact: true }).waitFor()
    await t.page.getByLabel('Cash received').fill('2.14')
    assert.equal(await dialog.getByRole('button', { name: 'Save Only' }).isDisabled(), true)
    await t.page.getByLabel('Cash received').fill('2.151')
    assert.equal(await dialog.getByRole('button', { name: 'Save Only' }).isDisabled(), true)
    // 2^52 - 1 cents = 45035996273704.95, inclusive.
    await t.page.getByLabel('Cash received').fill('45035996273704.95')
    assert.equal(await dialog.getByRole('button', { name: 'Save Only' }).isEnabled(), true)
    await t.page.getByLabel('Cash received').fill('45035996273704.96')
    assert.equal(await dialog.getByRole('button', { name: 'Save Only' }).isDisabled(), true)
    await t.page.getByLabel('Cash received').fill('2.15')
    await t.page.evaluate(() => {
      const original = Storage.prototype.setItem
      Storage.prototype.setItem = function(key, value) {
        if (key.startsWith('cash-checkout:')) throw new DOMException('Fixture storage denied', 'QuotaExceededError')
        return original.call(this, key, value)
      }
      window.restoreCheckoutStorage = () => { Storage.prototype.setItem = original }
    })
    await t.page.getByRole('button', { name: 'Save Only' }).click()
    await dialog.getByText(/Sale not sent. Browser recovery storage is unavailable/).waitFor()
    assert.equal(salePosts, 0, 'Never POST without durable checkout recovery key')
    await t.page.evaluate(() => { window.restoreCheckoutStorage(); delete window.restoreCheckoutStorage })
    await dialog.getByRole('button', { name: 'Save Only' }).click()
    await t.page.getByRole('heading', { name: 'Cash receipt #601' }).waitFor()
    assert.equal(salePosts, 1)
    await t.check()
    await t.context.close()
    console.log('PASS POS-06 zero-value fractional line blocked; valid cent checkout succeeds')
  }

  {
    const t = await scenario('stock-history-source-references', {
      role: 'Owner', hasProducts: true, stockAlertsFixture: true
    })
    await t.login()
    await t.page.getByRole('heading', { name: 'Business Dashboard', exact: true }).waitFor()
    await t.page.locator('.app-sidebar .nav-entry').filter({ hasText: 'Inventory' }).click()
    await t.page.getByText('Blue Shirt', { exact: true }).waitFor()
    assert.equal(await t.page.getByLabel('Stock adjustments', { exact: true }).count(), 0)
    await t.page.getByRole('button', { name: 'History' }).first().click()
    await t.page.getByRole('heading', { name: 'Stock movement history' }).waitFor()
    assert.equal(await t.page.locator('#stock-search').count(), 0)
    await t.page.getByText('Source line #89').waitFor()
    await t.page.getByText('Source line #77').waitFor()
    const sourceTable = t.page.locator('.retail-stock-list .product-form')
      .filter({ has: t.page.getByRole('heading', { name: 'Stock movement history' }) })
      .locator('table')
    assert.match(await sourceTable.innerText(), /Goods received/)
    assert.match(await sourceTable.innerText(), /Cash sale/)
    await t.page.getByRole('button', { name: 'Back to inventory' }).click()
    await t.page.locator('#stock-search').waitFor()
    await t.check()
    await t.context.close()
    console.log('PASS inventory movement history shows receiving and cash sale source line IDs')
  }

  {
    const t = await scenario('owner-verified-stock-alerts', {
      role: 'Owner', hasProducts: true, stockAlertsFixture: true, locationCount: 2,
      width: 360, height: 780
    })
    await t.login()
    await t.page.getByRole('heading', { name: 'Business Dashboard', exact: true }).waitFor()
    await t.page.getByText('2 stock alerts · 1 out of stock', { exact: true }).waitFor()
    assert.equal(await t.page.locator('.business-kpi-card').filter({ hasText: 'Stock Alerts' }).count(), 0)
    assert.equal(await t.page.locator('.business-stock-alerts li').count(), 2)
    await t.page.locator('.business-stock-alerts li').filter({ hasText: 'Out of stock' }).waitFor()
    assert.ok(await t.page.evaluate(() => document.documentElement.scrollWidth) <= 361,
      'Configured stock alerts must not cause horizontal overflow')
    await t.screenshot('BUS-01-verified-stock-alerts-mobile-360')
    await t.page.getByRole('button', { name: 'View stock alerts in Inventory' }).click()
    await t.page.getByRole('heading', { name: 'Inventory', exact: true, level: 2 }).waitFor()
    assert.equal(await t.page.locator('#stock-location').getAttribute('data-selected-id'), '1',
      'Dashboard must select the location of the first real alert')
    const alertsToggle = t.page.getByRole('checkbox', { name: /Alerts only/ })
    assert.ok(await alertsToggle.isChecked(), 'Alerts Only should be active after dashboard navigation')
    await t.page.getByText('Blue Shirt', { exact: true }).waitFor()
    assert.equal(await t.page.getByText('Fine Notebook').count(), 0)
    assert.equal(await t.page.getByLabel('Stock adjustments').count(), 0,
      'Alert filtering should not open the unrelated adjustment workflow')
    assert.equal(await t.page.locator('.masters-pages').count(), 0,
      'Single-page alerts should not show disabled pagination controls')
    assert.ok(t.stockQueries.some(path => path.includes('/locations/1?') && path.includes('alertsOnly=true')),
      'Server must filter records at the selected location, not the entire business')
    await t.screenshot('BUS-27-stock-alerts-filter-mobile-360')
    await t.page.locator('#stock-location').click()
    await t.page.locator('#stock-location-search-option-2').click()
    await t.page.getByText('Red Bag', { exact: true }).waitFor()
    assert.ok(await alertsToggle.isChecked(), 'Location switching retains Alerts Only')
    assert.ok(t.stockQueries.some(path => path.includes('/locations/2?') && path.includes('alertsOnly=true')))
    await t.screenshot('BUS-27-alerts-other-location-mobile-360')
    assert.ok(await t.page.evaluate(() => document.documentElement.scrollWidth) <= 361,
      'Alerts table and filter should not overflow mobile viewport')
    const historyButton = t.page.getByRole('button', { name: 'History' }).first()
    const adjustButton = t.page.getByRole('button', { name: 'Adjust' }).first()
    assert.ok(await historyButton.evaluate(button =>
      button.getBoundingClientRect().right <= window.innerWidth - 15),
      'History action must be visible without horizontal table scrolling')
    assert.ok(await adjustButton.evaluate(button =>
      button.getBoundingClientRect().right <= window.innerWidth - 15),
      'Adjust action must be visible without horizontal table scrolling')
    await t.page.locator('#stock-location').click()
    await t.page.locator('#stock-location-search-option-1').click()
    await t.page.getByText('Blue Shirt', { exact: true }).waitFor()
    await alertsToggle.uncheck()
    await t.page.getByText('Fine Notebook', { exact: true }).waitFor()
    assert.ok(t.stockQueries.some(path => path.includes('/locations/1?') && !path.includes('alertsOnly=true')),
      'Unchecking restores the unfiltered Inventory API query')
    await t.check()
    await t.context.close()
    console.log('PASS owner configured stock alerts / navigation / mobile')
  }


  {
    const t = await scenario('stock-transfer-dispatch-partial-receive', {
      role: 'Owner', locationCount: 2, hasProducts: true, width: 360, height: 780
    })
    t.page.on('dialog', dialog => dialog.accept())
    const base = '**/api/businesses/1/stock/transfers'
    let transfer = null
    let received = 0
    let returned = 0
    let dispatches = 0
    let receiveAttempts = 0
    let receiptKey = ''
    const product = { id: 11, name: 'Blue Shirt', sku: 'BLUE-11', unitCode: 'PCS', availableStock: 10 }
    await t.page.route(base + '/options', route => response(route, 200, { canWrite: true, isOwner: true,
      locations: [{ id: 1, name: 'Main Shop', canAccess: true }, { id: 2, name: 'Second Location', canAccess: true }] }))
    await t.page.route(base + '?*', route => response(route, 200, { items: transfer ? [transfer] : [], hasMore: false }))
    await t.page.route('**/api/businesses/1/products?*', route =>
      response(route, 200, { items: [product], total: 1, pageSize: 20 }))
    await t.page.route(base, route => {
      const body = route.request().postDataJSON()
      assert.equal(body.fromLocationId, 2)
      assert.equal(body.toLocationId, 1)
      assert.equal(body.dispatchNow, true)
      assert.deepEqual(body.lines, [{ productId: 11, quantity: 4 }])
      dispatches++
      transfer = { id: 101, fromLocationId: 2, toLocationId: 1, reason: body.reason, status: 'InTransit' }
      return response(route, 200, { id: 101, status: 'InTransit' })
    })
    await t.page.route(base + '/101', route => response(route, 200, { transfer,
      lines: [{ id: 51, productId: 11, name: 'Blue Shirt', unitCode: 'PCS', quantity: 4,
        received, damaged: 0, missing: 0, returned, remaining: 4 - received - returned }],
      history: [...(received ? [{ id: 201, transferLineId: 51, quantity: 2, kind: 'Received', reason: '' }] : []), ...(returned ? [{ id: 202, transferLineId: 51, quantity: 2, kind: 'Returned', reason: 'Received back at source' }] : [])] }))
    await t.page.route(base + '/101/receive', route => {
      const body = route.request().postDataJSON()
      if (body.kind === 'Returned') {
        assert.equal(body.expectedRemaining, 2)
        assert.equal(body.quantity, 2)
        assert.equal(body.reason, 'Received back at source')
        assert.equal(body.lineId, 51)
        returned = 2
        transfer = { ...transfer, status: 'Completed' }
        return response(route, 200, { id: 202, status: 'Completed' })
      }
      assert.equal(body.expectedRemaining, 4)
      assert.equal(body.quantity, 2)
      assert.equal(body.lineId, 51)
      receiveAttempts++
      if (receiveAttempts === 1) {
        receiptKey = body.requestKey
        received = 2
        return route.abort()
      }
      assert.equal(body.requestKey, receiptKey)
      return response(route, 200, { id: 201, status: 'InTransit' })
    })
    await t.page.route(base + '/in-transit?*', route => response(route, 200, { hasMore: false,
      items: [{ id: 51, transferId: 101, name: 'Blue Shirt', unitCode: 'PCS',
        fromLocationId: 2, toLocationId: 1, dispatched: 4, remaining: 4 - received }] }))
    await t.login()
    await t.page.getByRole('button', { name: 'Open navigation' }).click()
    await t.page.locator('.app-sidebar .nav-entry').filter({ hasText: 'Inventory' }).click()
    await t.page.getByRole('button', { name: 'Stock Transfer', exact: true }).click()
    await t.page.getByRole('button', { name: 'New transfer' }).click()
    assert.equal(await t.page.getByLabel('From location').inputValue(), '1', 'Owner source defaults to the selected inventory location')
    assert.equal(await t.page.getByLabel('To location').inputValue(), '0', 'Destination must be chosen explicitly')
    await t.page.getByLabel('From location').selectOption('2')
    await t.page.getByLabel('To location').selectOption('1')
    await t.page.getByLabel('Search product / scan barcode').fill('BLUE-11')
    await t.page.getByRole('button', { name: 'Search', exact: true }).click()
    await t.page.getByRole('button', { name: 'Add', exact: true }).click()
    await t.page.getByLabel('Transfer quantity for Blue Shirt').fill('4')
    await t.page.getByLabel('Transfer reason').fill('Replenish main shop')
    await t.page.getByRole('button', { name: 'Approve & dispatch' }).click()
    await t.page.getByRole('heading', { name: 'Transfer #101 — InTransit' }).waitFor()
    await t.page.locator('#transfer-line').selectOption('51')
    await t.page.locator('#transfer-receive-qty').fill('2')
    await t.page.getByRole('button', { name: 'Post receiving' }).click()
    await t.page.getByRole('button', { name: 'Retry same operation' }).waitFor()
    await t.page.getByRole('button', { name: 'Retry same operation' }).click()
    await t.page.getByText('Transfer operation recorded. Status: InTransit', { exact: true }).waitFor()
    assert.equal(dispatches, 1)
    assert.equal(receiveAttempts, 2)
    await t.page.getByRole('button', { name: 'Back to transfers' }).click()
    await t.page.getByLabel('Show transfers').selectOption('transit')
    const report = t.page.getByRole('table', { name: 'In-transit stock' })
    await report.getByText('Blue Shirt · PCS').waitFor()
    const transitCells = report.getByRole('row', { name: /Blue Shirt/ }).getByRole('cell')
    assert.equal(await transitCells.nth(-2).innerText(), '2')
    assert.equal(await transitCells.last().innerText(), 'Unknown')
    await report.getByRole('button', { name: '#101' }).click()
    await t.page.locator('#transfer-line').selectOption('51')
    await t.page.getByRole('button', { name: 'Receive remaining quantity' }).click()
    assert.equal(await t.page.locator('#transfer-receive-qty').inputValue(), '2')
    await t.page.locator('#transfer-kind').selectOption('Returned')
    await t.page.locator('#transfer-receive-reason').fill('Received back at source')
    await t.page.getByRole('button', { name: 'Post receiving' }).click()
    await t.page.getByRole('heading', { name: 'Transfer #101 — Completed' }).waitFor()
    assert.equal(returned, 2)
    assert.equal(await t.page.getByRole('button', { name: 'Post receiving' }).count(), 0)
    assert.ok(await t.page.evaluate(() => document.documentElement.scrollWidth) <= 361)
    await t.check()
    await t.context.close()
    console.log('PASS stock transfer dispatch, partial receiving replay and in-transit report')
  }

  // Business owner: one compact master workspace presents each level independently.
  for (const width of [1366, 360]) {
    const t = await scenario('product-master-levels-' + width, {
      role: 'Owner', hasProducts: true, productsFixture: true, width, height: 780
    })
    const tree = [
      { id: 1, name: 'General', parentId: null, isActive: true },
      { id: 2, name: 'Clothing', parentId: null, isActive: true },
      { id: 21, name: 'Menswear', parentId: 2, isActive: true },
      { id: 31, name: 'Shirts', parentId: 21, isActive: true }
    ]
    await t.page.route('**/api/businesses/1/products/options*', route =>
      response(route, 200, {
        categories: tree, brands: [{ id: 41, name: 'Raymond', isActive: true }],
        units: [{ id: 51, name: 'Pieces', code: 'PCS', isActive: true }]
      }))
    await t.page.route('**/api/businesses/1/categories?*', route => {
      const params = new URL(route.request().url()).searchParams
      const level = Number(params.get('level'))
      const parent = Number(params.get('parentId') || 0)
      const items = tree.filter(item =>
        (level === 1 ? item.parentId === null :
          level === 2 ? item.parentId === 2 : level === 3 ? item.parentId === 21 : true) &&
        (!parent || item.parentId === parent))
      return response(route, 200, { items, total: items.length, page: 1, pageSize: 20 })
    })
    await t.page.route('**/api/businesses/1/brands?*', route =>
      response(route, 200, {
        items: [{ id: 41, name: 'Raymond', isActive: true }], total: 1, page: 1, pageSize: 20
      }))
    await t.page.route('**/api/businesses/1/units?*', route =>
      response(route, 200, {
        items: [{ id: 51, name: 'Pieces', code: 'PCS', isActive: true }],
        total: 1, page: 1, pageSize: 20
      }))
    await t.login()
    if (width === 360) await t.page.getByRole('button', { name: 'Open navigation' }).click()
    await t.page.locator('.app-sidebar .nav-entry').filter({ hasText: 'Business Settings' }).click()
    await t.page.getByRole('tab', { name: 'Product Masters', exact: true }).click()
    await t.page.getByRole('heading', { name: 'Product Masters' }).waitFor()
    assert.equal(await t.page.locator('.business-master-tabs button').count(), 5)
    await t.page.getByRole('button', { name: 'Subgroups', exact: true }).click()
    assert.equal(await t.page.locator('#master-name').count(), 0, 'Master register starts without entry controls')
    await t.page.getByRole('button', { name: 'Add subgroup', exact: true }).click()
    await t.page.locator('#master-parent').click()
    await t.page.locator('#master-parent-search-option-2').click()
    assert.equal(await t.page.locator('#master-filter-parent').count(), 0, 'Entry does not show unrelated list filters')
    await t.page.getByRole('button', { name: 'Cancel', exact: true }).click()
    await t.page.locator('#master-filter-parent').click()
    await t.page.locator('#master-filter-parent-search-option-2').click()
    await t.page.getByText('Menswear', { exact: true }).first().waitFor()
    await t.page.getByRole('button', { name: 'Categories', exact: true }).click()
    await t.page.getByRole('button', { name: 'Add category', exact: true }).click()
    await t.page.locator('#master-parent').click()
    await t.page.locator('#master-parent-search-option-21').click()
    await t.page.getByRole('button', { name: 'Cancel', exact: true }).click()
    await t.page.locator('#master-filter-parent').click()
    await t.page.locator('#master-filter-parent-search-option-21').click()
    await t.page.getByText('Shirts', { exact: true }).first().waitFor()
    await t.page.getByRole('button', { name: 'Brands', exact: true }).click()
    await t.page.getByText('Raymond', { exact: true }).waitFor()
    await t.page.getByRole('button', { name: 'Units', exact: true }).click()
    await t.page.getByText('Pieces', { exact: true }).waitFor()
    if (width === 360) assert.ok(await t.page.evaluate(() => document.documentElement.scrollWidth) <= 361,
      'All five master tabs must remain readable without horizontal page overflow')
    await t.screenshot('BUS-10-classification-masters-' + width)
    await t.check()
    await t.context.close()
    console.log('PASS independent Group/Subgroup/Category/Brand/Unit master tabs at', width)
  }

  {
    const t = await scenario('owner-pos-credit-recovery', { role: 'Owner', hasProducts: true, ownerPos: true })
    let savedCredit = null
    let invalidCreditReceipt = true
    let posts = 0
    await t.page.route('**/api/businesses/1/dashboard', route => response(route, 200, {
      ...dashboard('Owner', true, 0, 1, 1, false, false, true), creditPaymentEnabled: true
    }))
    await t.page.route('**/api/businesses/1/cash-sales/products?*', route => response(route, 200, [
      { id: 71, name: 'Credit Item', sku: 'CREDIT-71', barcode: null, salePrice: 100, available: 10, unitCode: 'PCS' }
    ]))
    await t.page.route('**/api/businesses/1/cash-sales/customers?*', route => response(route, 200, [
      { id: 61, name: 'Credit Customer', phone: '1234567890' }
    ]))
    await t.page.route('**/api/businesses/1/credit-sales', async route => {
      const req = route.request().postDataJSON()
      posts++
      assert.equal(req.customerId, 61)
      assert.equal(req.tendered, 0)
      assert.equal(req.dueDate, '2026-12-02')
      assert.equal(req.lines[0].productId, 71)
      savedCredit = { id: 81, businessId: 1, locationId: 1, requestKey: req.requestKey, customerId: 61, customerName: 'Credit Customer',
        creditDueDate: req.dueDate, paymentMethod: 'Credit', total: 100, outstanding: 100, tendered: 0,
        currencyCode: 'INR', postedAtUtc: '2026-11-25T04:00:00Z', printAvailable: true,
        lines: [{ id: 82, productName: 'Credit Item', quantity: 1, unitPrice: 100, lineTotal: 100, unitCode: 'PCS' }] }
      return route.abort('failed')
    })
    await t.page.route('**/api/businesses/1/credit-sales/receipt?*', route => {
      const key = new URL(route.request().url()).searchParams.get('requestKey')
      return savedCredit?.requestKey === key ? response(route, 200, invalidCreditReceipt ? { ...savedCredit, total: 101 } : savedCredit) : response(route, 404, {})
    })
    await t.login()
    await t.page.locator('.app-sidebar .nav-entry').filter({ hasText: 'Open POS Checkout' }).click()
    await t.page.getByRole('button', { name: /Add Credit Item/ }).click()
    let customerCreates = 0
    await t.page.route('**/api/businesses/1/customers', route => {
      if (route.request().method() !== 'POST') return route.fallback()
      customerCreates++
      assert.deepEqual(route.request().postDataJSON(), { name: 'New Customer', phone: '9876543210', email: '' })
      if (customerCreates === 1) return response(route, 400, { message: 'Customer could not be saved.' })
      return response(route, 201, { id: 62, name: 'New Customer', phone: '9876543210' })
    })
    const customerLayout = () => t.page.locator('.pos-basket').evaluate(el => {
      const rect = el.getBoundingClientRect()
      return { width: rect.width, height: rect.height, scrollHeight: document.documentElement.scrollHeight }
    })
    const beforeCustomer = await customerLayout()
    await t.page.getByRole('button', { name: 'New customer', exact: true }).click()
    const customerDialog = t.page.getByRole('dialog', { name: 'New customer', exact: true })
    await customerDialog.waitFor()
    assert.deepEqual(await customerLayout(), beforeCustomer, 'Customer entry must not resize POS')
    await customerDialog.locator('#pos-new-customer-name').fill('New Customer')
    await customerDialog.locator('#pos-new-customer-phone').fill('9876543210')
    await customerDialog.getByRole('button', { name: 'Save customer' }).click()
    await customerDialog.getByRole('alert').getByText('Customer could not be saved.').waitFor()
    assert.equal(await customerDialog.locator('#pos-new-customer-name').inputValue(), 'New Customer')
    assert.deepEqual(await customerLayout(), beforeCustomer)
    await customerDialog.getByRole('button', { name: 'Save customer' }).click()
    await customerDialog.waitFor({ state: 'hidden' })
    await t.page.getByText('New Customer', { exact: true }).waitFor()
    assert.equal(customerCreates, 2)
    assert.equal(await t.page.getByRole('spinbutton', { name: 'Quantity of Credit Item' }).inputValue(), '1')
    await t.page.getByRole('button', { name: 'Walk-in', exact: true }).click()
    await t.page.getByLabel('Payment method', { exact: true }).selectOption('Credit')
    assert.equal(await t.page.getByRole('button', { name: 'Record credit sale' }).isDisabled(), true)
    await t.page.getByRole('button', { name: 'Select customer' }).click()
    await t.page.getByPlaceholder('Customer name or phone').fill('Credit')
    await t.page.getByRole('button', { name: 'Credit Customer · 1234567890' }).click()
    await t.page.getByLabel('Due date', { exact: true }).fill('2026-12-02')
    await t.page.getByLabel('Confirm unpaid credit sale').check()
    await t.page.getByRole('button', { name: 'Record credit sale' }).click()
    const recovery = t.page.getByRole('region', { name: 'Pending sale recovery' })
    await recovery.getByText('Receipt status could not be verified. Do not create another sale.', { exact: true }).waitFor()
    assert.equal(await t.page.getByRole('heading', { name: 'Credit invoice #81' }).count(), 0)
    assert.equal(posts, 1)
    invalidCreditReceipt = false
    await recovery.getByRole('button', { name: 'Check status again' }).click()
    await t.page.getByRole('heading', { name: 'Credit invoice #81' }).waitFor()
    assert.equal(posts, 1)
    assert.equal(await t.page.getByRole('link', { name: 'Print receipt', exact: true }).count(), 0)
    assert.equal(await t.page.getByRole('link', { name: 'Print credit invoice' }).getAttribute('href'),
      '/api/businesses/1/credit-sales/business-invoices/81/pdf?locationId=1')
    await t.screenshot('credit-invoice-posted')
    await t.page.getByRole('button', { name: 'New sale' }).click()
    await t.page.getByRole('heading', { name: 'New Sale', exact: true }).waitFor()
    await t.check()
    await t.context.close()
    console.log('PASS owner POS credit recovery without duplicate posting')
  }

  {
    const t = await scenario('owner-credit-payment-recovery', { role: 'Owner', hasProducts: true })
    let registerSession = null
    await t.page.route('**/api/businesses/1/cash-register/current?*', route => {
      assert.equal(new URL(route.request().url()).searchParams.get('locationId'), '1')
      return response(route, 200, { currencyCode: 'INR', canOpen: !registerSession, session: registerSession })
    })
    await t.page.route('**/api/businesses/1/cash-register/open', route => {
      registerSession = { ...route.request().postDataJSON(), id: 95, actorUserId: 10,
        currencyCode: 'INR', openedAtUtc: '2026-11-27T09:00:00Z', closedAtUtc: null }
      return response(route, 200, registerSession)
    })
    let saved = null
    let posts = 0
    let limit = 500
    let limitWrites = 0
    await t.page.route('**/api/businesses/1/customers/61/credit-limit', route => {
      assert.equal(route.request().method(), 'PUT')
      assert.deepEqual(route.request().postDataJSON(), { limit: 750, expectedLimit: 500, reason: 'Approved credit increase' })
      limitWrites++
      if (limitWrites === 1) return response(route, 409, { message: 'Credit limit update failed.' })
      limit = 750
      return response(route, 200, { id: 61, creditLimit: limit })
    })
    await t.page.route('**/api/businesses/1/customers?*', route => response(route, 200, {
      items: [{ id: 61, name: 'Credit Customer', phone: '1234567890', email: '', isActive: true, creditLimit: limit }],
      total: 1, page: 1, pageSize: 20
    }))
    await t.page.route('**/api/businesses/1/customers/61/credit-ledger?*', route => response(route, 200, {
      customerId: 61, name: 'Credit Customer', creditLimit: limit, canCollect: true, registerRequired: true,
      totals: [{ currencyCode: 'INR', debit: 100, paid: saved ? 40 : 0, outstanding: saved ? 60 : 100, invoiceCount: 1 }],
      items: [{ id: 81, locationId: 1, locationName: 'Main Shop', currencyCode: 'INR', debit: 100, paid: saved ? 40 : 0,
        outstanding: saved ? 60 : 100, creditDueDate: '2026-12-02', postedAtUtc: '2026-11-25T04:00:00Z' }],
      hasMore: false
    }))
    await t.page.route('**/api/businesses/1/customers/61/credit-invoices/81/payments*', async route => {
      if (route.request().method() === 'POST') {
        posts++
        const req = route.request().postDataJSON()
        assert.equal(req.amount, 40)
        assert.equal(req.expectedOutstanding, 100)
        assert.equal(req.cashReceivedConfirmed, true)
        saved = { id: 91, saleId: 81, amount: req.amount, requestKey: req.requestKey,
          method: 'Cash', postedAtUtc: '2026-11-25T04:00:00Z' }
        return route.abort('failed')
      }
      const key = new URL(route.request().url()).searchParams.get('requestKey')
      return response(route, 200, { items: saved && (!key || key === saved.requestKey) ? [saved] : [], hasMore: false })
    })
    await t.login()
    await t.page.locator('.app-sidebar .nav-entry').filter({ hasText: 'Customers' }).first().click()
    assert.equal(await t.page.locator('#contact-name').count(), 0, 'Customer register opens without an entry form')
    await t.page.getByRole('button', { name: 'Add Customer', exact: true }).click()
    await t.page.getByRole('heading', { name: 'New customer' }).waitFor()
    assert.equal(await t.page.locator('#contact-search').count(), 0)
    await t.page.getByRole('button', { name: 'Cancel', exact: true }).click()
    await t.page.getByRole('button', { name: 'Edit Credit Customer' }).click()
    const contactLayout = () => t.page.locator('form.product-form').evaluate(form => {
      const rect = form.getBoundingClientRect()
      return { width: rect.width, height: rect.height, scrollHeight: document.documentElement.scrollHeight }
    })
    const originalLayout = await contactLayout()
    await t.page.getByRole('button', { name: 'Change credit limit' }).click()
    const dialog = t.page.getByRole('dialog', { name: 'Change credit limit' })
    await dialog.waitFor()
    assert.deepEqual(await contactLayout(), originalLayout)
    await dialog.locator('#customer-credit-limit').fill('750')
    assert.equal(await dialog.getByRole('button', { name: 'Save credit limit' }).isDisabled(), true)
    await dialog.locator('#customer-credit-reason').fill('Approved credit increase')
    await dialog.getByRole('button', { name: 'Save credit limit' }).click()
    await dialog.getByRole('alert').getByText('Credit limit update failed.').waitFor()
    assert.equal(await dialog.locator('#customer-credit-limit').inputValue(), '750')
    await dialog.getByRole('button', { name: 'Save credit limit' }).click()
    await dialog.waitFor({ state: 'hidden' })
    await t.page.getByText('INR 750.00', { exact: true }).waitFor()
    assert.equal(await t.page.locator('#contact-name').inputValue(), 'Credit Customer')
    assert.equal(limitWrites, 2)
    await t.page.getByRole('button', { name: 'Cancel', exact: true }).click()
    await t.page.getByRole('button', { name: 'Credit ledger for Credit Customer' }).click()
    assert.equal(await t.page.locator('#contact-search').count(), 0, 'Ledger opens without the customer register')
    await t.page.getByRole('button', { name: 'Receive payment #81' }).click()
    const paymentRegister = t.page.getByRole('region', { name: 'Cash register' })
    await paymentRegister.getByRole('button', { name: 'Open Shift' }).waitFor()
    assert.equal(await t.page.getByLabel('Cash received (INR)', { exact: true }).isDisabled(), true)
    assert.equal(await t.page.getByLabel('Cash already received for this invoice.').isDisabled(), true)
    await paymentRegister.getByLabel('Opening cash (INR)').fill('100')
    await paymentRegister.getByRole('button', { name: 'Open Shift' }).click()
    await paymentRegister.getByText('Shift #95 open · Opening cash INR 100.00').waitFor()
    await t.page.getByLabel('Cash received (INR)', { exact: true }).fill('40')
    assert.equal(await t.page.getByRole('button', { name: 'Record payment', exact: true }).isDisabled(), true)
    await t.page.getByLabel('Cash already received for this invoice.').check()
    await t.page.getByRole('button', { name: 'Record payment', exact: true }).click()
    await t.page.getByRole('button', { name: 'Check saved payment' }).waitFor()
    await t.page.getByRole('button', { name: 'Close payment' }).click()
    await t.page.getByRole('button', { name: 'Close ledger' }).click()
    await t.page.getByRole('button', { name: 'Credit ledger for Credit Customer' }).click()
    await t.page.getByRole('button', { name: 'Check saved payment' }).click()
    await t.page.getByText('Payment #91 recorded.', { exact: false }).waitFor()
    await t.page.getByRole('button', { name: 'Receive payment #81' }).waitFor()
    assert.equal(posts, 1)
    await t.page.getByRole('button', { name: 'Receive payment #81' }).click()
    await t.page.getByRole('cell', { name: '#91', exact: true }).waitFor()
    await t.check()
    await t.context.close()
    console.log('PASS owner credit payment recovery without duplicate posting')
  }

  {
    const t = await scenario('product-inline-category-unit-brand', {
      role: 'Owner', hasProducts: true, productsFixture: true
    })
    const categories = [
      { id: 1, name: 'General', parentId: null, isActive: true },
      { id: 2, name: 'Clothing', parentId: null, isActive: true },
      { id: 21, name: 'Menswear', parentId: 2, isActive: true }
    ]
    const units = [{ id: 1, name: 'Item', code: 'ITEM' }]
    const brands = []
    let savedProduct = null
    await t.page.route('**/api/businesses/1/products/options*', route =>
      response(route, 200, { categories, units, brands }))
    await t.page.route('**/api/businesses/1/categories', route => {
      if (route.request().method() !== 'POST') return route.fallback()
      const body = route.request().postDataJSON()
      const fixture = { 'New Group': [71, null], 'New Subgroup': [72, 71], Shirts: [31, 21] }[body.name]
      assert.ok(fixture)
      assert.equal(body.parentId, fixture[1])
      const created = { id: fixture[0], name: body.name, parentId: body.parentId, isActive: true }
      categories.push(created)
      return response(route, 201, created)
    })
    await t.page.route('**/api/businesses/1/units', route => {
      if (route.request().method() !== 'POST') return route.fallback()
      const body = route.request().postDataJSON()
      assert.equal(body.name, 'Box')
      assert.equal(body.code, 'BOX')
      units.push({ id: 32, name: body.name, code: body.code })
      return response(route, 201, { id: 32, name: body.name, code: body.code, isActive: true })
    })
    await t.page.route('**/api/businesses/1/brands', route => {
      if (route.request().method() !== 'POST') return route.fallback()
      const body = route.request().postDataJSON()
      assert.equal(body.name, 'Raymond')
      brands.push({ id: 33, name: body.name })
      return response(route, 201, { id: 33, name: body.name, isActive: true })
    })
    await t.page.route('**/api/businesses/1/products', route => {
      if (route.request().method() !== 'POST') return route.fallback()
      savedProduct = route.request().postDataJSON()
      return response(route, 201, { id: 41 })
    })

    await t.login()
    await t.page.locator('.app-sidebar .nav-entry').filter({ hasText: 'Products' }).click()
    await t.page.getByRole('button', { name: 'Add Product' }).click()
    await t.page.getByRole('heading', { name: 'New product' }).waitFor()
    await t.page.locator('#product-name').fill('Cotton Shirt')
    await t.page.locator('#product-price').fill('1299')
    assert.equal(await t.page.locator('#product-barcode').isVisible(), true)
    assert.equal(await t.page.locator('#product-sku').isVisible(), true)
    assert.equal(await t.page.locator('#product-brand').isVisible(), false, 'Optional fields must not clutter basic creation')
    assert.equal(await t.page.locator('#product-reorder').isVisible(), false)
    await t.page.getByText('More product details (optional)', { exact: true }).click()
    assert.equal(await t.page.locator('#product-brand').isVisible(), true)
    assert.equal(await t.page.locator('#product-tax').count(), 0)
    await t.page.locator('#product-barcode').fill('8901234567890')
    await t.page.locator('#product-sku').fill('COTTON-01')

    await t.page.getByRole('button', { name: '+ Add group', exact: true }).click()
    const groupDialog = t.page.getByRole('dialog', { name: 'Add group', exact: true })
    await groupDialog.locator('#inline-master-name').fill('New Group')
    await groupDialog.getByRole('button', { name: 'Add & select' }).click()
    await t.page.waitForFunction(() => document.querySelector('#product-group')?.getAttribute('data-selected-id') === '71')
    await t.page.getByRole('button', { name: '+ Add subgroup', exact: true }).click()
    const subgroupDialog = t.page.getByRole('dialog', { name: 'Add subgroup', exact: true })
    await subgroupDialog.locator('#inline-master-name').fill('New Subgroup')
    await subgroupDialog.getByRole('button', { name: 'Add & select' }).click()
    await t.page.waitForFunction(() => document.querySelector('#product-subgroup')?.getAttribute('data-selected-id') === '72')
    await t.page.locator('#product-group').click()
    await t.page.locator('#product-group-search-option-2').click()
    await t.page.locator('#product-subgroup').click()
    await t.page.locator('#product-subgroup-search-option-21').click()
    const productLayout = () => t.page.locator('form.product-form').evaluate(form => {
      const rect = form.getBoundingClientRect()
      return { x: rect.x, y: rect.y, width: rect.width, height: rect.height, scrollHeight: document.documentElement.scrollHeight }
    })
    await t.page.getByRole('button', { name: '+ Add category' }).scrollIntoViewIfNeeded()
    const categoryLayout = await productLayout()
    await t.page.getByRole('button', { name: '+ Add category' }).click()
    const categoryDialog = t.page.getByRole('dialog', { name: 'Add category', exact: true })
    await categoryDialog.waitFor()
    assert.deepEqual(await productLayout(), categoryLayout, 'Add category must not shift product form')
    await categoryDialog.locator('#inline-master-name').fill('Shirts')
    await t.page.getByRole('button', { name: 'Add & select' }).click()
    await t.page.waitForFunction(() =>
      document.querySelector('#product-category')?.getAttribute('data-selected-id') === '31')
    assert.equal(await t.page.locator('#product-category span').innerText(), 'Shirts')
    assert.equal(await t.page.locator('#product-brand').getAttribute('data-selected-id'), '0')

    await t.page.locator('#product-unit').scrollIntoViewIfNeeded()
    const unitLayout = await productLayout()
    await t.page.locator('#product-unit').click()
    const stockUnitDialog = t.page.getByRole('dialog', { name: 'Select stock unit' })
    await stockUnitDialog.getByRole('columnheader', { name: 'Code', exact: true }).waitFor()
    assert.deepEqual(await productLayout(), unitLayout, 'Stock unit lookup must not shift product form')
    await t.page.keyboard.press('Escape')
    await stockUnitDialog.waitFor({ state: 'hidden' })
    await t.page.getByRole('button', { name: '+ Add unit' }).scrollIntoViewIfNeeded()
    const inlineUnitLayout = await productLayout()
    await t.page.getByRole('button', { name: '+ Add unit' }).click()
    await t.page.getByRole('dialog', { name: 'Add unit', exact: true }).waitFor()
    assert.deepEqual(await productLayout(), inlineUnitLayout, 'Add unit must not shift product form')
    await t.page.locator('#inline-master-name').fill('Box')
    await t.page.locator('#inline-master-code').fill('BOX')
    await t.page.getByRole('button', { name: 'Add & select' }).click()
    await t.page.waitForFunction(() => document.querySelector('#product-unit')?.getAttribute('data-selected-id') === '32')
    await t.page.getByText('Sale price / BOX (INR, optional)', { exact: true }).waitFor()
    assert.equal(await t.page.locator('#product-price').inputValue(), '1299')
    assert.equal(await t.page.getByRole('button', { name: 'Save product' }).isDisabled(), true)
    await t.page.locator('#product-unit-review').check()

    await t.page.getByRole('button', { name: '+ Add brand' }).scrollIntoViewIfNeeded()
    const brandLayout = await productLayout()
    await t.page.getByRole('button', { name: '+ Add brand' }).click()
    const brandDialog = t.page.getByRole('dialog', { name: 'Add brand', exact: true })
    await brandDialog.waitFor()
    assert.deepEqual(await productLayout(), brandLayout, 'Add brand must not shift product form')
    await brandDialog.locator('#inline-master-name').fill('Discard this')
    await t.page.keyboard.press('Escape')
    await brandDialog.waitFor({ state: 'hidden' })
    await t.page.getByRole('button', { name: '+ Add brand' }).click()
    assert.equal(await brandDialog.locator('#inline-master-name').inputValue(), '')
    assert.equal(await t.page.locator('#product-name').inputValue(), 'Cotton Shirt')
    await t.page.locator('#inline-master-name').fill('Raymond')
    await t.page.getByRole('button', { name: 'Add & select' }).click()
    await t.page.waitForFunction(() => document.querySelector('#product-brand')?.getAttribute('data-selected-id') === '33')
    await t.page.getByRole('region', { name: 'Alternate units (optional)' }).waitFor({ state: 'visible' })
    assert.equal(await t.page.getByRole('button', { name: '+ Add alternate unit' }).isVisible(), true)
    await t.page.getByRole('button', { name: '+ Add alternate unit' }).click()
    await t.page.locator('#product-conversion-unit-0').scrollIntoViewIfNeeded()
    const alternateLayout = await productLayout()
    await t.page.locator('#product-conversion-unit-0').click()
    const alternateDialog = t.page.getByRole('dialog', { name: 'Alternate unit 1', exact: true })
    await alternateDialog.getByRole('columnheader', { name: 'Code', exact: true }).waitFor()
    assert.deepEqual(await productLayout(), alternateLayout, 'Alternate unit lookup must not shift product form')
    await alternateDialog.getByRole('searchbox').fill('ITEM')
    await t.page.locator('#product-conversion-unit-0-search-option-1').click()
    await t.page.getByLabel('Conversion factor 1').fill('0')
    assert.equal(await t.page.getByRole('button', { name: 'Save product' }).isDisabled(), true)
    await t.page.getByLabel('Conversion factor 1').fill('0.125')
    await t.page.getByText('1 ITEM = 0.125 BOX', { exact: true }).waitFor()
    assert.equal(await t.page.getByLabel('Alternate selling price 1').getAttribute('placeholder'), '162.38 INR')
    assert.equal(await t.page.getByLabel('Alternate selling price 1').inputValue(), '', 'Automatic price must not become a fixed override')
    await t.page.getByLabel('Alternate selling price 1').fill('0')
    assert.equal(await t.page.getByRole('button', { name: 'Save product' }).isDisabled(), true)
    await t.page.getByLabel('Alternate selling price 1').fill('150.25')
    await t.page.getByRole('button', { name: 'Save product' }).click()
    await t.page.getByText('Product added.', { exact: false }).waitFor()
    assert.equal(savedProduct.name, 'Cotton Shirt')
    assert.equal(savedProduct.sku, 'COTTON-01')
    assert.equal(savedProduct.barcode, '8901234567890')
    assert.equal(savedProduct.categoryId, 31)
    assert.equal(savedProduct.unitId, 32)
    assert.equal(savedProduct.brandId, 33)
    assert.equal(savedProduct.salePrice, 1299)
    assert.deepEqual(savedProduct.conversions, [{ unitId: 1, factor: 0.125, salePrice: 150.25 }])
    await t.check()
    await t.context.close()
    console.log('PASS Product inline category, unit and brand creation without leaving form')
  }

  {
    const t = await scenario('product-create-uncertain-review', { role: 'Owner', productsFixture: true })
    let attempts = 0
    let reviewed = false
    await t.page.route('**/api/businesses/1/products?*', route => {
      if (new URL(route.request().url()).searchParams.get('search') === 'Local namkeen') {
        reviewed = true
        return response(route, 200, { items: [], total: 0, page: 1, pageSize: 20 })
      }
      return route.fallback()
    })
    await t.page.route('**/api/businesses/1/products', route => {
      if (route.request().method() !== 'POST') return route.fallback()
      attempts++
      return route.abort('connectionreset')
    })
    await t.login()
    await t.page.locator('.app-sidebar .nav-entry').filter({ hasText: 'Products' }).click()
    await t.page.getByRole('button', { name: 'Add Product', exact: true }).click()
    await t.page.locator('#product-name').fill('Local namkeen')
    await t.page.getByRole('button', { name: 'Save product', exact: true }).click()
    await t.page.getByText('Creation status is unknown.', { exact: false }).waitFor()
    assert.equal(await t.page.getByRole('button', { name: 'Save product', exact: true }).isDisabled(), true)
    assert.equal(await t.page.locator('#product-name').inputValue(), 'Local namkeen')
    const reviewResponse = t.page.waitForResponse(response => new URL(response.url()).pathname.endsWith('/products') && new URL(response.url()).searchParams.get('search') === 'Local namkeen')
    await t.page.getByRole('button', { name: 'Review My Products', exact: true }).click()
    await reviewResponse
    await t.page.getByRole('heading', { name: 'New product' }).waitFor({ state: 'hidden' })
    assert.equal(await t.page.locator('#product-search').inputValue(), 'Local namkeen')
    assert.equal(attempts, 1)
    // The query must be sent, not just copied into the search box.
    assert.equal(reviewed, true)
    await t.check()
    await t.context.close()
    console.log('PASS uncertain standalone product creation requires review before retry')
  }

  {
    const t = await scenario('product-empty-master-setup', { role: 'Owner', productsFixture: true })
    await t.page.route('**/api/businesses/1/products/options*', route =>
      response(route, 200, { categories: [], units: [], brands: [] }))
    await t.login()
    await t.page.locator('.app-sidebar .nav-entry').filter({ hasText: 'Products' }).click()
    await t.page.getByRole('button', { name: 'Add Product', exact: true }).click()
    await t.page.getByRole('heading', { name: 'New product' }).waitFor()
    await t.page.locator('#product-name').fill('First Product')
    await t.page.locator('#product-price').fill('10')
    assert.equal(await t.page.getByRole('button', { name: 'Save product' }).isDisabled(), true)
    await t.page.getByRole('button', { name: '+ Add group', exact: true }).click()
    await t.page.getByRole('dialog', { name: 'Add group', exact: true }).waitFor()
    await t.page.keyboard.press('Escape')
    await t.page.getByRole('button', { name: '+ Add unit', exact: true }).click()
    await t.page.getByRole('dialog', { name: 'Add unit', exact: true }).waitFor()
    await t.page.keyboard.press('Escape')
    assert.equal(await t.page.locator('#product-name').inputValue(), 'First Product')
    await t.check()
    await t.context.close()
    console.log('PASS empty masters can be created without leaving product entry')
  }

  {
    const t = await scenario('product-inline-create-refresh-failure', {
      role: 'Owner', hasProducts: true, productsFixture: true
    })
    let reads = 0
    let brandCreates = 0
    let productCreates = 0
    await t.page.route('**/api/businesses/1/products/options*', route => {
      reads++
      if (brandCreates > 0) return response(route, 503, { message: 'Options service offline' })
      return response(route, 200, {
        categories: [{ id: 1, name: 'General', parentId: null, isActive: true }],
        units: [{ id: 1, name: 'Item', code: 'ITEM', isActive: true }], brands: []
      })
    })
    await t.page.route('**/api/businesses/1/brands', route => {
      brandCreates++
      assert.equal(route.request().method(), 'POST')
      assert.equal(route.request().postDataJSON().name, 'Fresh Brand')
      return response(route, 201, { id: 77, name: 'Fresh Brand', isActive: true })
    })
    await t.page.route('**/api/businesses/1/products', route => {
      productCreates++
      assert.equal(route.request().method(), 'POST')
      assert.equal(route.request().postDataJSON().brandId, 77)
      return response(route, 201, { id: 78 })
    })
    await t.login()
    await t.page.locator('.app-sidebar .nav-entry').filter({ hasText: 'Products' }).click()
    await t.page.getByRole('button', { name: 'Add Product' }).click()
    await t.page.locator('#product-name').fill('Checked Product')
    await t.page.locator('#product-price').fill('25')
    await t.page.getByText('More product details (optional)', { exact: true }).click()
    await t.page.getByRole('button', { name: '+ Add brand' }).click()
    const input = t.page.locator('#inline-master-name')
    await input.fill(' ')
    await input.press('Enter')
    assert.equal(brandCreates, 0, 'Enter must respect validation and cannot bypass disabled Add')
    assert.equal(await t.page.getByRole('button', { name: 'Save product' }).isDisabled(), true,
      'Product submission must wait for inline master resolution')
    await input.fill('Fresh Brand')
    await t.page.getByRole('button', { name: 'Add & select' }).click()
    await t.page.getByText(/Master created and selected, but the options list could not refresh/).waitFor()
    assert.equal(brandCreates, 1)
    assert.equal(await t.page.getByRole('dialog', { name: 'Add brand', exact: true }).count(), 0,
      'Successful create must close the dialog even if read refresh failed')
    assert.equal(await t.page.locator('#product-brand').getAttribute('data-selected-id'), '77',
      'The committed Brand ID must remain selected as an optimistic fallback')
    await t.page.getByRole('button', { name: 'Save product' }).click()
    await t.page.getByText('Product added.', { exact: false }).waitFor()
    assert.equal(productCreates, 1)
    assert.equal(brandCreates, 1, 'Failed options GET must not cause duplicate master creates')
    await t.check()
    await t.context.close()
    console.log('PASS Product inline create cannot duplicate on options refresh failure')
  }

  {
    const t = await scenario('owner-product-reorder-control', {
      role: 'Owner', hasProducts: true, productsFixture: true
    })
    await t.login()
    await t.page.getByRole('heading', { name: 'Business Dashboard', exact: true }).waitFor()
    await t.page.locator('.app-sidebar .nav-entry').filter({ hasText: 'Products' }).first().click()
    await t.page.getByRole('heading', { name: 'Products', exact: true, level: 2 }).waitFor()
    await t.page.getByRole('button', { name: 'Edit' }).first().click()
    assert.equal(await t.page.locator('#product-reorder').inputValue(), '4')
    await t.page.locator('#product-reorder').fill('3.5')
    assert.equal(await t.page.locator('#product-reorder').inputValue(), '3.5')
    await t.screenshot('BUS-06-reorder-level-edit-desktop')
    await t.check()
    await t.context.close()
    console.log('PASS product reorder threshold edit UI')
  }

  {
    const t = await scenario('owner-operational-mobile', {
      role: 'Owner', hasProducts: true, pendingApprovals: 1, width: 360, height: 780
    })
    await t.login()
    await t.page.getByRole('heading', { name: 'Business Dashboard', exact: true }).waitFor()
    assert.ok(await t.page.evaluate(() => document.documentElement.scrollWidth) <= 361,
      'Operational overview should fit 360px mobile')
    await t.screenshot('BUS-01-owner-operational-mobile-360')
    await t.check()
    await t.context.close()
    console.log('PASS BUS-01 operational owner mobile layout')
  }

  {
    const t = await scenario('owner-cash-summary-mobile', {
      role: 'Owner', hasProducts: true, cashSalesFixture: true, width: 360, height: 780
    })
    await t.login()
    await t.page.getByRole('heading', { name: 'Business Dashboard', exact: true }).waitFor()
    await t.page.getByText('Cash receipt #41').waitFor()
    assert.ok(await t.page.evaluate(() => document.documentElement.scrollWidth) <= 361,
      'Connected cash reporting must not cause horizontal mobile overflow')
    await t.screenshot('BUS-01-owner-cash-summary-mobile-360')
    await t.check()
    await t.context.close()
    console.log('PASS BUS-01 connected cash reporting on 360px mobile')
  }

  {
    const t = await scenario('customer-outstanding-report', { role: 'Owner', hasProducts: true })
    await t.page.route('**/api/businesses/1/customers/outstanding-report?*', route => {
      const params = new URL(route.request().url()).searchParams
      const empty = params.get('search') === 'missing'
      const overdue = params.get('overdueOnly') === 'true'
      return response(route, 200, { businessDate: '2026-11-25', timeZoneId: 'Asia/Kolkata',
        totals: empty ? [] : [{ currencyCode: 'INR', outstanding: overdue ? 30 : 100,
          notDue: overdue ? 0 : 70, overdue: 30, days1To30: 20, days31To60: 10,
          days61To90: 0, daysOver90: 0, invoiceCount: overdue ? 2 : 3 }],
        items: empty ? [] : [{ customerId: 61, name: 'Credit Customer', isActive: false,
          currencyCode: 'INR', outstanding: overdue ? 30 : 100, overdue: 30,
          oldestDueDate: '2026-10-20', invoiceCount: overdue ? 2 : 3 }], page: 1, hasMore: false })
    })
    await t.login()
    await t.page.locator('.app-sidebar .nav-entry').filter({ hasText: 'Reports' }).first().click()
    await t.page.getByRole('tab', { name: 'Outstanding' }).click()
    await t.page.getByRole('heading', { name: 'Customer Outstanding' }).waitFor()
    await t.page.getByRole('row').filter({ hasText: 'Credit Customer' }).getByText('100.00', { exact: true }).waitFor()
    assert.equal(await t.page.getByRole('button', { name: 'Next', exact: true }).count(), 0)
    await t.page.getByRole('row').filter({ hasText: 'Credit Customer' }).getByText('Inactive', { exact: true }).waitFor()
    await t.page.getByLabel('Show', { exact: true }).selectOption('overdue')
    await t.page.getByRole('row').filter({ hasText: 'Credit Customer' }).getByText('100.00', { exact: true }).waitFor({ state: 'hidden' })
    await t.page.getByRole('table', { name: 'Customer balances' }).getByText('Credit Customer', { exact: false }).waitFor()
    for (const width of [1366, 768, 360]) {
      await t.page.setViewportSize({ width, height: 820 })
      assert.ok(await t.page.evaluate(() => document.documentElement.scrollWidth) <= width + 1)
      await t.screenshot('customer-outstanding-' + width)
    }
    await t.page.getByLabel('Customer search').fill('missing')
    await t.page.getByRole('button', { name: 'Search / Refresh' }).click()
    await t.page.getByText('No matching unpaid credit invoices.', { exact: true }).waitFor()
    await t.check()
    await t.context.close()
    console.log('PASS outstanding report filtering and responsive layout')
  }

  {
    const t = await scenario('business-owner-all-tabs', { role: 'Owner', hasProducts: true })
    let registerSession = null
    await t.page.route('**/api/businesses/1/cash-register/current?*', route => {
      assert.equal(new URL(route.request().url()).searchParams.get('locationId'), '1')
      return response(route, 200, { currencyCode: 'INR', canOpen: !registerSession, session: registerSession })
    })
    await t.page.route('**/api/businesses/1/cash-register/open', route => {
      registerSession = { ...route.request().postDataJSON(), id: 95, actorUserId: 10,
        currencyCode: 'INR', openedAtUtc: '2026-11-27T09:00:00Z', closedAtUtc: null }
      return response(route, 200, registerSession)
    })
    await t.page.route('**/api/businesses/1/dashboard', route => response(route, 200, {
      ...dashboard('Owner', true), cashRegisterRequired: true
    }))
    const team = [{ userId: 10, email: 'qa@example.test', roleCode: 'Owner', isActive: true }]
    let staffResets = 0
    let staffStatusWrites = 0
    await t.page.route('**/api/businesses/1/staff', route => {
      if (route.request().method() === 'GET') return response(route, 200, team)
      const input = route.request().postDataJSON()
      assert.deepEqual(input, { email: 'new@example.test', password: 'StaffPassword123!', roleCode: 'Manager', locationIds: [1] })
      const member = { userId: 81, email: input.email, roleCode: input.roleCode, locationIds: input.locationIds, isActive: true }
      team.push(member)
      return response(route, 200, member)
    })
    await t.page.route('**/api/businesses/1/staff/81/reset-password', route => {
      assert.equal(route.request().method(), 'POST')
      assert.deepEqual(route.request().postDataJSON(), { password: 'ChangedPassword123!', reason: 'Approved staff password reset' })
      staffResets++
      return response(route, 204)
    })
    await t.page.route('**/api/businesses/1/staff/81/status', route => {
      assert.equal(route.request().method(), 'PUT')
      const input = route.request().postDataJSON()
      assert.deepEqual(input, { isActive: staffStatusWrites !== 0, expectedIsActive: staffStatusWrites === 0 })
      team[1].isActive = input.isActive
      staffStatusWrites++
      return response(route, 204)
    })
    await t.login()
    await t.page.getByRole('heading', { name: 'Business Dashboard', exact: true }).waitFor()
    assert.equal(await t.page.locator('.app-sidebar .nav-entry').filter({ hasText: 'Cash Register' }).count(), 0,
      'Unreleased cash register must not appear in the owner workspace')
    assert.ok(await t.page.locator('.app-sidebar .nav-entry').count() <= 10)
    assert.equal(await t.page.locator('.app-sidebar .nav-entry').filter({ hasText: 'Staff & Access' }).count(), 0)
    assert.equal(await t.page.locator('.app-sidebar .nav-entry').filter({ hasText: 'Product Masters' }).count(), 0)
    await t.page.getByRole('button', { name: 'Manage staff', exact: true }).click()
    await t.page.getByRole('heading', { name: 'Team Access', exact: true }).waitFor()
    assert.equal(await t.page.getByRole('tab', { name: 'Staff & Access' }).getAttribute('aria-selected'), 'true')
    const modules = [
      ['Products', 'Products', 'BUS-06-products-compact'],
      ['Purchase Orders', 'Purchase Orders', 'BUS-20-purchases-compact'],
      ['Inventory', 'Inventory', 'BUS-27-inventory-compact'],
      ['Product Masters', 'Product Masters', null],
      ['Suppliers', 'Suppliers', null],
      ['Customers', 'Customers', null],
      ['Sales & Returns', 'Sales & Returns', 'BUS-35-posted-sales-compact'],
      ['Reports', 'Reports', null],
      ['Staff & Access', 'Team Access', null],
      ['Business Settings', 'Business Settings', null]
    ]
    for (const [label, heading, shot] of modules) {
      const settingsChild = ['Product Masters', 'Staff & Access'].includes(label)
      await t.page.locator('.app-sidebar .nav-entry').filter({ hasText: settingsChild ? 'Business Settings' : label }).first().click()
      if (settingsChild) await t.page.getByRole('tab', { name: label, exact: true }).click()
      await t.page.getByRole('heading', { name: heading, exact: true, level: 2 }).waitFor()
      assert.equal(await t.page.locator('.business-page-header').count(), 0,
        label + ': duplicated page hero must not render')
      assert.equal(await t.page.locator('.business-module-title').count(), 0,
        label + ': old icon/title/description hero must not render')
      if (await t.page.locator('.business-module-heading').count() > 0) {
        const headerHeight = await t.page.locator('.business-module-heading').first()
          .evaluate(header => header.getBoundingClientRect().height)
        assert.ok(headerHeight >= 63, label + ': common module header should be 64px minimum')
      }
      if (label === 'Staff & Access') {
        await t.page.getByRole('cell', { name: 'qa@example.test', exact: true }).waitFor()
        assert.equal(await t.page.locator('#staff-email').count(), 0)
        await t.page.getByRole('button', { name: 'Add Team Member', exact: true }).click()
        await t.page.locator('#staff-email').fill('new@example.test')
        assert.equal(await t.page.getByRole('table').count(), 0)
        await t.page.getByRole('button', { name: 'Cancel', exact: true }).click()
        await t.page.getByRole('cell', { name: 'qa@example.test', exact: true }).waitFor()
        assert.equal(await t.page.locator('#staff-email').count(), 0)
        await t.page.getByRole('button', { name: 'Add Team Member', exact: true }).click()
        await t.page.locator('#staff-email').fill('new@example.test')
        await t.page.locator('#staff-password').fill('StaffPassword123!')
        await t.page.locator('#staff-password-confirm').fill('DifferentPassword123!')
        assert.equal(await t.page.getByRole('button', { name: 'Save', exact: true }).isDisabled(), true)
        await t.page.locator('#staff-password-confirm').fill('StaffPassword123!')
        await t.page.getByRole('button', { name: 'Save', exact: true }).click()
        const staffRow = t.page.getByRole('row').filter({ hasText: 'new@example.test' })
        await staffRow.getByRole('cell', { name: 'Active', exact: true }).waitFor()
        await staffRow.getByRole('button', { name: 'Manage', exact: true }).click()
        await staffRow.getByRole('button', { name: 'Reset password', exact: true }).click()
        await t.page.locator('#reset-staff-password').fill('ChangedPassword123!')
        await t.page.locator('#reset-staff-confirm').fill('ChangedPassword123!')
        await t.page.locator('#reset-staff-reason').fill('Approved staff password reset')
        await t.page.getByRole('button', { name: 'Reset password', exact: true }).click()
        await staffRow.waitFor()
        assert.equal(staffResets, 1)
        t.page.once('dialog', dialog => dialog.accept())
        await staffRow.getByRole('button', { name: 'Manage', exact: true }).click()
        await staffRow.getByRole('button', { name: 'Deactivate', exact: true }).click()
        await staffRow.getByRole('cell', { name: 'Inactive', exact: true }).waitFor()
        t.page.once('dialog', dialog => dialog.accept())
        await staffRow.getByRole('button', { name: 'Manage', exact: true }).click()
        await staffRow.getByRole('button', { name: 'Activate', exact: true }).click()
        await staffRow.getByRole('cell', { name: 'Active', exact: true }).waitFor()
        assert.equal(staffStatusWrites, 2)
        for (const width of [360, 768, 1366]) {
          await t.page.setViewportSize({ width, height: 820 })
          assert.ok(await t.page.evaluate(() => document.documentElement.scrollWidth) <= width + 1, 'Staff workspace must fit viewport')
          await staffRow.getByRole('button', { name: 'Manage', exact: true }).waitFor()
          if (width <= 1024) assert.equal(await t.page.locator('.staff-table .staff-desktop-meta:visible').count(), 0, 'Tablet staff layout must use compact columns')
          await t.screenshot('owner-staff-list-' + width)
          await staffRow.getByRole('button', { name: 'Manage', exact: true }).click()
          await staffRow.getByRole('button', { name: 'Reset password', exact: true }).waitFor()
          assert.ok(await t.page.evaluate(() => document.documentElement.scrollWidth) <= width + 1, 'Expanded staff actions must fit viewport')
          await t.screenshot('owner-staff-actions-' + width)
          await staffRow.getByRole('button', { name: 'Manage', exact: true }).click()
        }
        await t.page.setViewportSize({ width: 1366, height: 768 })
        console.log('PASS Owner staff creation, password reset and active/inactive controls (mocked API)')
      }
      if (label === 'Sales & Returns') {
        assert.equal(await t.page.getByRole('tab', { name: 'Exchanges' }).count(), 0)
        assert.equal(await t.page.getByText('Under construction', { exact: true }).count(), 0)
        await t.page.route('**/api/businesses/1/cash-sales/business-receipts?*', route => {
          const params = new URL(route.request().url()).searchParams
          assert.equal(params.get('locationId'), '0')
          const matched = params.get('search') === '42' && params.get('fromDate') === '2026-11-23' && params.get('toDate') === '2026-11-23'
          return response(route, 200, { items: matched
            ? [{ id: 42, locationId: 1, locationName: 'Main Shop', customerName: 'Sample Customer',
                paymentMethod: 'Cash', status: 'Partial return', printAvailable: true,
                total: 24, currencyCode: 'INR', postedAtUtc: '2026-11-23T06:00:00Z' }]
            : [], total: matched ? 1 : 0, pageSize: 10, totals: matched ? [{ currencyCode: 'INR', total: 24, cash: 24, credit: 0 }] : [], hasMore: false })
        })
        await t.page.getByLabel('Invoice / customer').fill('42')
        await t.page.getByLabel('From date').fill('2026-11-23')
        await t.page.getByLabel('To date').fill('2026-11-23')
        await t.page.getByRole('button', { name: 'Search', exact: true }).click()
        await t.page.getByRole('row').filter({ hasText: '#42' }).getByText('INR 24.00').waitFor()
        let postedReturn = null
        await t.page.route('**/api/businesses/1/cash-sales/business-receipts/42?*', route => {
          assert.equal(route.request().method(), 'GET')
          assert.equal(new URL(route.request().url()).searchParams.get('locationId'), '1')
          return response(route, 200, { id: 42, total: 24, tendered: 30, currencyCode: 'INR', printAvailable: true,
            postedAtUtc: '2026-11-23T06:00:00Z',
            locationName: 'Main Shop', customerName: 'Sample Customer', customerId: 9,
            lines: [{ id: 1, productName: 'Loose Rice', productSku: 'RICE-KG', unitCode: 'KG',
              unitPrice: 96, quantity: 0.25, lineTotal: 24,
              conversionFactor: 0.4, baseUnitCode: 'BAG',
              returnedQuantity: postedReturn ? 0.175 : 0.05, remainingQuantity: postedReturn ? 0.075 : 0.2,
              returnedAmount: postedReturn ? 16.8 : 4.8, remainingAmount: postedReturn ? 7.2 : 19.2 }] })
        })
        let firstReturnRequest = null
        let returnAttempts = 0
        await t.page.route('**/api/businesses/1/cash-sales/business-receipts/42/returns?*', route => {
          const params = new URL(route.request().url()).searchParams
          assert.equal(params.get('locationId'), '1')
          return response(route, 200, { items: postedReturn ? [postedReturn] : [], hasMore: false })
        })
        await t.page.route('**/api/businesses/1/cash-sales/business-receipts/42/returns', route => {
          assert.equal(route.request().method(), 'POST')
          const request = route.request().postDataJSON()
          assert.equal(request.expectedRefund, 12)
          assert.equal(request.cashRefundConfirmed, true)
          assert.equal(request.lines[0].restock, false)
          returnAttempts++
          if (returnAttempts === 1) {
            firstReturnRequest = request
            postedReturn = { id: 81, saleId: 42, requestKey: request.requestKey, total: 12,
              reason: request.reason, postedAtUtc: '2026-11-23T07:00:00Z',
              lines: [{ saleLineId: 1, quantity: 0.125, amount: 12, restock: false }] }
            return route.abort()
          }
          assert.deepEqual(request, firstReturnRequest)
          return response(route, 200, postedReturn)
        })
        assert.equal(await t.page.getByRole('button', { name: 'View invoice 42' }).count(), 0)
        await t.page.getByRole('button', { name: 'Receipt #42' }).click()
        const receipt = t.page.getByRole('region', { name: 'Cash receipt' })
        const originalLines = receipt.getByRole('table', { name: 'Original posted sale lines' })
        await originalLines.getByText('Loose Rice', { exact: true }).waitFor()
        await originalLines.getByText('RICE-KG', { exact: true }).waitFor()
        await originalLines.getByRole('cell', { name: '0.25 KG', exact: true }).waitFor()
        await originalLines.getByRole('cell', { name: 'INR 24.00', exact: true }).waitFor()
        await receipt.getByText('Sample Customer', { exact: true }).waitFor()
        await receipt.getByText('Main Shop', { exact: true }).waitFor()
        await receipt.getByText(/Change INR 6\.00/).waitFor()
        assert.equal(await receipt.getByRole('link', { name: 'Print receipt' }).getAttribute('href'),
          '/api/businesses/1/cash-sales/business-receipts/42/pdf?locationId=1')
        await t.page.route('**/api/businesses/1/cash-sales/business-receipts/42/return-estimate', route => {
          assert.equal(route.request().method(), 'POST')
          const request = route.request().postDataJSON()
          assert.equal(request.locationId, 1)
          assert.equal(request.lines[0].lineId, 1)
          const qty = request.lines[0].quantity
          return response(route, 200, { receiptId: 42, currencyCode: 'INR', total: qty * 96,
            lines: [{ lineId: 1, quantity: qty, amount: qty * 96 }], canPost: true })
        })
        await t.page.route('**/api/businesses/1/cash-sales/products?*', route => {
          assert.equal(new URL(route.request().url()).searchParams.get('locationId'), '1')
          return response(route, 200, [{ id: 99, name: 'Replacement Item', sku: 'REPL-99',
            salePrice: 20, available: 2, unitCode: 'PCS', conversions: [] }])
        })
        await t.page.route('**/api/businesses/1/cash-sales/business-receipts/42/exchange-estimate', route => {
          assert.equal(route.request().method(), 'POST')
          assert.deepEqual(route.request().postDataJSON(), { locationId: 1, discountAmount: 0,
            returns: [{ lineId: 1, quantity: 0.125, restock: true }],
            replacements: [{ productId: 99, quantity: 1, expectedUnitPrice: 20, expectedBaseUnitCode: 'PCS', expectedInventoryMode: 'StockManaged' }] })
          return response(route, 200, { currencyCode: 'INR', returnTotal: 12, replacementTotal: 20,
            difference: 8, settlement: 'Collect', canPost: false })
        })
        await receipt.getByRole('button', { name: 'Estimate exchange' }).click()
        const exchange = receipt.getByRole('region', { name: 'Exchange estimate' })
        await exchange.getByRole('spinbutton', { name: 'Exchange quantity for Loose Rice' }).fill('0.125')
        await exchange.getByLabel('Exchange condition for Loose Rice').selectOption('restock')
        await exchange.getByRole('button', { name: 'Add replacement' }).click()
        await t.page.getByRole('dialog', { name: 'Replacement products' }).getByRole('button', { name: /Replacement Item/ }).click()
        await exchange.getByRole('button', { name: 'Calculate exchange' }).click()
        await exchange.getByText('Estimated collection: INR 8.00').waitFor()
        assert.equal(returnAttempts, 0, 'Exchange preview must not post a return')
        assert.equal(await exchange.getByRole('button', { name: 'Record exchange' }).count(), 0)
        await exchange.getByRole('spinbutton', { name: 'Replacement quantity for Replacement Item' }).fill('2')
        assert.equal(await exchange.getByText('Estimated collection: INR 8.00').count(), 0)
        await receipt.getByRole('button', { name: 'Close exchange' }).click()
        await receipt.getByRole('button', { name: 'Estimate return' }).click()
        const estimate = receipt.getByRole('region', { name: 'Return estimate' })
        await estimate.getByText('Sold: 0.25 · Returned: 0.05 · Remaining: 0.2 KG', { exact: true }).waitFor()
        await estimate.getByRole('button', { name: 'Select remaining quantity' }).click()
        await estimate.getByRole('button', { name: 'Calculate estimate' }).click()
        await estimate.getByText('Estimated return amount: INR 19.20', { exact: true }).waitFor()
        const quantity = estimate.getByRole('spinbutton', { name: 'Return quantity for Loose Rice' })
        await quantity.fill('0.225')
        assert.equal(await estimate.getByRole('button', { name: 'Calculate estimate' }).isDisabled(), true)
        await quantity.fill('0.001')
        await estimate.getByText('Enter a quantity that converts exactly to three stock decimals.').waitFor()
        assert.equal(await estimate.getByRole('button', { name: 'Calculate estimate' }).isDisabled(), true)
        await quantity.fill('0.125')
        await estimate.getByText('0.05 BAG stock equivalent', { exact: true }).waitFor()
        await estimate.getByRole('button', { name: 'Calculate estimate' }).click()
        await estimate.getByText('Estimated return amount: INR 12.00', { exact: true }).waitFor()
        const record = estimate.getByRole('button', { name: 'Record return', exact: true })
        assert.equal(await record.isDisabled(), true)
        await estimate.getByLabel('Stock disposition — Loose Rice').selectOption('no-stock')
        await estimate.getByLabel('Return reason').fill('Damaged goods')
        const returnRegister = estimate.getByRole('region', { name: 'Cash register' })
        await returnRegister.getByRole('button', { name: 'Open Shift' }).waitFor()
        assert.equal(await estimate.getByRole('checkbox').isDisabled(), true)
        await returnRegister.getByLabel('Opening cash (INR)').fill('100')
        await returnRegister.getByRole('button', { name: 'Open Shift' }).click()
        await returnRegister.getByText('Shift #95 open · Opening cash INR 100.00').waitFor()
        await estimate.getByRole('checkbox').check()
        await t.screenshot('BUS-38-return-confirmation-desktop')
        const viewport = t.page.viewportSize()
        for (const width of [768, 360]) {
          await t.page.setViewportSize({ width, height: 800 })
          assert.ok(await t.page.evaluate(() => document.documentElement.scrollWidth) <= width + 1,
            'Return confirmation must fit ' + width + 'px without page overflow')
          await t.screenshot('BUS-38-return-confirmation-' + width)
        }
        await t.page.setViewportSize(viewport)
        await record.click()
        const recovery = receipt.getByRole('region', { name: 'Return recovery' })
        await recovery.getByRole('alert').waitFor()
        await recovery.getByRole('button', { name: 'Check posted return' }).click()
        await receipt.getByText(/Return #81 recorded: INR 12.00/).waitFor()
        assert.equal(returnAttempts, 1)
        const history = receipt.getByRole('region', { name: 'Return history' })
        await history.getByRole('button', { name: 'Return #81' }).click()
        await history.getByText(/Not restocked/).waitFor()
        await receipt.getByRole('button', { name: 'Estimate return' }).click()
        await receipt.getByText('Sold: 0.25 · Returned: 0.175 · Remaining: 0.075 KG', { exact: true }).waitFor()
        await receipt.getByRole('button', { name: 'Close estimate' }).click()
        registerSession = null
        let exchangePosts = 0
        let savedExchange
        await t.page.route('**/api/businesses/1/cash-sales/products?*', route =>
          response(route, 200, [{ id: 99, name: 'Replacement Item', sku: 'REPL-99',
            salePrice: 20, available: 3, unitCode: 'PCS',
            conversions: [{ unitId: 51, unitCode: 'BOX', factor: 2, salePrice: 40 }] }]))
        const expectedReplacementLines = [
          { productId: 99, quantity: 1, expectedUnitPrice: 40, expectedBaseUnitCode: 'PCS',
            expectedInventoryMode: 'StockManaged', unitId: 51, expectedFactor: 2 },
          { productId: 99, quantity: 1, expectedUnitPrice: 20, expectedBaseUnitCode: 'PCS',
            expectedInventoryMode: 'StockManaged' }
        ]
        await t.page.route('**/api/businesses/1/cash-sales/business-receipts/42/exchange-estimate', route => {
          assert.deepEqual(route.request().postDataJSON().replacements, expectedReplacementLines)
          return response(route, 200, { currencyCode: 'INR', returnTotal: 7.2, replacementTotal: 60,
            difference: 52.8, settlement: 'Collect', canPost: true })
        })
        await t.page.route('**/api/businesses/1/cash-sales/business-receipts/42/exchanges', route => {
          exchangePosts++
          const request = route.request().postDataJSON()
          assert.equal(request.expectedSettlement, 52.8)
          assert.deepEqual(request.replacements, expectedReplacementLines)
          assert.equal(request.discountAmount, 0)
          assert.equal(request.settlementConfirmed, true)
          savedExchange = { returnId: 82, originalSaleId: 42, replacementSaleId: 43,
            requestKey: request.requestKey, reason: request.reason, currencyCode: 'INR',
            returnTotal: 7.2, replacementTotal: 60, difference: 52.8, settlement: 'Collect' }
          return route.abort()
        })
        await t.page.route('**/api/businesses/1/cash-sales/business-receipts/42/exchanges?*', route => {
          assert.equal(route.request().method(), 'GET')
          assert.equal(new URL(route.request().url()).searchParams.get('requestKey'), savedExchange.requestKey)
          return response(route, 200, savedExchange)
        })
        await receipt.getByRole('button', { name: 'Estimate exchange' }).click()
        await exchange.getByRole('spinbutton', { name: 'Exchange quantity for Loose Rice' }).fill('0.075')
        await exchange.getByLabel('Exchange condition for Loose Rice').selectOption('restock')
        await exchange.getByRole('button', { name: 'Add replacement' }).click()
        await t.page.getByRole('dialog', { name: 'Replacement products' }).getByRole('button', { name: /Replacement Item/ }).click()
        await exchange.getByLabel('Replacement unit for Replacement Item').selectOption('51')
        await exchange.getByRole('button', { name: 'Add replacement' }).click()
        await t.page.getByRole('dialog', { name: 'Replacement products' }).getByRole('button', { name: /Replacement Item/ }).click()
        const replacementUnits = exchange.getByLabel('Replacement unit for Replacement Item')
        assert.equal(await replacementUnits.count(), 2)
        assert.equal(await replacementUnits.nth(0).inputValue(), '51')
        assert.equal(await replacementUnits.nth(1).inputValue(), '0')
        await replacementUnits.nth(1).selectOption('51')
        assert.equal(await replacementUnits.nth(1).inputValue(), '0')
        await exchange.getByRole('button', { name: 'Calculate exchange' }).click()
        await exchange.getByText('Estimated collection: INR 52.80').waitFor()
        const postExchange = exchange.getByRole('button', { name: 'Record exchange' })
        assert.equal(await postExchange.isDisabled(), true)
        await exchange.getByLabel('Exchange reason').fill('Customer exchange')
        const exchangeRegister = exchange.getByRole('region', { name: 'Cash register' })
        await exchangeRegister.getByRole('button', { name: 'Open Shift' }).waitFor()
        assert.equal(await exchange.getByRole('checkbox').isDisabled(), true)
        await exchangeRegister.getByLabel('Opening cash (INR)').fill('100')
        await exchangeRegister.getByRole('button', { name: 'Open Shift' }).click()
        await exchangeRegister.getByText('Shift #95 open · Opening cash INR 100.00').waitFor()
        await exchange.getByRole('checkbox').check()
        await postExchange.click()
        const exchangeRecovery = receipt.getByRole('region', { name: 'Exchange recovery' })
        await exchangeRecovery.getByRole('alert').waitFor()
        assert.equal(await receipt.getByRole('button', { name: 'Estimate return' }).count(), 0)
        await exchangeRecovery.getByRole('button', { name: 'Check posted exchange' }).click()
        await receipt.getByText('Exchange recorded: Return #82, replacement invoice #43.').waitFor()
        assert.equal(exchangePosts, 1, 'Lookup-only recovery must not post another exchange')
        await receipt.getByRole('button', { name: 'Back to receipts' }).click()
        assert.equal(await t.page.getByLabel('Invoice / customer').inputValue(), '42')
        assert.equal(await t.page.getByLabel('From date').inputValue(), '2026-11-23')
        assert.equal(await t.page.getByLabel('To date').inputValue(), '2026-11-23')
        await t.page.route('**/api/businesses/1/cash-sales/business-returns?*', route => {
          const params = new URL(route.request().url()).searchParams
          const matched = params.get('search') !== 'missing'
          return response(route, 200, { total: matched ? 1 : 0, pageSize: 10, hasMore: false,
            totals: matched ? [{ currencyCode: 'INR', refundTotal: 12, returnCount: 1 }] : [],
            items: matched ? [{ id: 81, saleId: 42, locationId: 1, locationName: 'Main Shop',
              customerName: 'Sample Customer', currencyCode: 'INR', total: 12, reason: 'Damaged goods',
              postedAtUtc: '2026-11-23T07:00:00Z', lines: [{ id: 1, productName: 'Loose Rice',
                productSku: 'RICE-KG', quantity: 0.125, unitCode: 'KG', amount: 12, restock: false }] }] : [] })
        })
        await t.page.getByRole('tab', { name: 'Returns', exact: true }).click()
        await t.page.getByRole('button', { name: 'Return #81' }).click()
        await t.page.getByRole('table', { name: 'Return 81 lines' }).getByRole('cell', { name: /Loose Rice.*RICE-KG/ }).waitFor()
        await t.page.getByRole('table', { name: 'Return 81 lines' }).getByText('Not restocked', { exact: true }).waitFor()
        assert.equal(await t.page.getByLabel('Return / invoice / customer').count(), 0)
        await t.page.getByRole('button', { name: 'Back to returns' }).click()
        await t.page.getByRole('button', { name: 'Return #81' }).click()
        await t.page.getByRole('button', { name: 'Invoice #42' }).click()
        await t.page.getByRole('region', { name: 'Cash receipt' }).getByText('Sample Customer', { exact: true }).waitFor()
        await t.page.getByRole('button', { name: 'Back to return details' }).click()
        await t.page.getByRole('table', { name: 'Return 81 lines' }).waitFor()
        await t.page.getByRole('button', { name: 'Back to returns' }).click()
        const originalViewport = t.page.viewportSize()
        for (const width of [1366, 768, 360]) {
          await t.page.setViewportSize({ width, height: 820 })
          assert.ok(await t.page.evaluate(() => document.documentElement.scrollWidth) <= width + 1)
          await t.screenshot('BUS-38-returns-register-' + width)
        }
        await t.page.setViewportSize(originalViewport)
        await t.page.getByLabel('Return / invoice / customer').fill('missing')
        await t.page.getByRole('button', { name: 'Search', exact: true }).click()
        await t.page.getByText('No matching posted returns.', { exact: true }).waitFor()
        await t.page.getByRole('button', { name: 'Clear filters' }).click()
        await t.page.getByRole('button', { name: 'Return #81' }).waitFor()
        await t.page.getByRole('tab', { name: 'Invoices', exact: true }).click()
      }
      if (label === 'Reports') {
        assert.deepEqual(await t.page.getByRole('tab').allTextContents().then(items => items.map(x => x.trim())), ['Sales', 'Outstanding', 'Day Closing'], 'Only integrated reports should be shown')
        await t.page.route('**/api/businesses/1/cash-sales/daily-report?*', route => {
          const params = new URL(route.request().url()).searchParams
          assert.equal(params.get('locationId'), '1')
          return response(route, 200, { date: params.get('date'), timeZoneId: 'Asia/Kolkata',
            totals: params.get('date') === '2026-11-23'
              ? [{ currencyCode: 'INR', receiptCount: 1, salesTotal: 24, returnCount: 1, refundTotal: 4.8, netSales: 19.2, cashCollected: 24, cashRefunded: 4.8 }] : [] })
        })
        await t.page.getByLabel('Business date').fill('2026-11-22')
        await t.page.getByText('No posted cash receipts or returns for this date and location.').waitFor()
        await t.page.getByLabel('Business date').fill('2026-11-23')
        const reportRow = t.page.getByRole('row').filter({ hasText: 'INR' })
        await reportRow.waitFor()
        assert.equal(await reportRow.getByText('24.00', { exact: true }).count(), 2)
        assert.equal(await reportRow.getByText('4.80', { exact: true }).count(), 2)
        await reportRow.getByText('19.20', { exact: true }).waitFor()
        let closedShift = null
        let closingWrites = 0
        let closingAttempts = 0
        let firstClosingKey = ''
        let savedClosing
        let registerSales = 80
        let registerCashIn = 20
        let registerCashOut = 5
        let movementWrites = 0
        let savedMovement
        const movementRows = []
        const shift = { id: 101, actorUserId: 7, currencyCode: 'INR', locationId: 1,
          openingCash: 100, openedAtUtc: '2026-11-23T06:00:00Z', closedAtUtc: null,
          closingExpectedCash: null, closingActualCash: null, variance: null, closingReason: null,
          closedByUserId: null, closingRequestKey: null }
        await t.page.route('**/api/businesses/1/cash-register?*', route =>
          response(route, 200, { items: closedShift ? [closedShift] : [shift], hasMore: false, canClose: true, canMove: true }))
        await t.page.route('**/api/businesses/1/cash-register/101/summary?*', route =>
          response(route, 200, { sessionId: 101, currencyCode: 'INR', openingCash: 100,
            cashSales: registerSales, cashRefunds: 5, netExchangeSettlement: 0, creditCollections: 10,
            cashIn: registerCashIn, cashOut: registerCashOut, expectedCash: 105 + registerSales + registerCashIn - registerCashOut }))
        await t.page.route('**/api/businesses/1/cash-register/101/movements?*', route => {
          const params = new URL(route.request().url()).searchParams
          assert.equal(params.get('locationId'), '1')
          return response(route, 200, { sessionId: 101, currencyCode: 'INR', page: Number(params.get('page')),
            hasMore: false, items: [...movementRows].reverse() })
        })
        await t.page.route('**/api/businesses/1/cash-register/101/movements', route => {
          const request = route.request().postDataJSON()
          assert.equal(request.locationId, 1)
          assert.equal(request.amount, 10)
          assert.ok(request.requestKey.length === 32)
          if (request.isCashIn) {
            if (!savedMovement) {
              savedMovement = request
              registerCashIn += 10
              movementWrites++
              movementRows.push({ id: 501, actorUserId: 10, isCashIn: true, amount: request.amount,
                reason: request.reason, postedAtUtc: '2026-11-23T07:00:00Z' })
              return route.abort()
            }
            assert.deepEqual(request, savedMovement)
          } else {
            assert.notEqual(request.requestKey, savedMovement.requestKey)
            registerCashOut += 10
            movementWrites++
            movementRows.push({ id: 502, actorUserId: 10, isCashIn: false, amount: request.amount,
              reason: request.reason, postedAtUtc: '2026-11-23T07:05:00Z' })
          }
          return response(route, 200, { ...request, id: request.isCashIn ? 501 : 502,
            registerSessionId: 101, actorUserId: 10, postedAtUtc: '2026-11-23T07:00:00Z' })
        })
        await t.page.route('**/api/businesses/1/cash-register/101/close', route => {
          const request = route.request().postDataJSON()
          closingAttempts++
          if (closingAttempts === 1) {
            assert.equal(request.expectedCash, 200)
            firstClosingKey = request.requestKey
            registerSales = 90
            return response(route, 409, { code: 'REGISTER_BALANCE_CHANGED', message: 'Register cash changed.' })
          }
          assert.notEqual(request.requestKey, firstClosingKey)
          assert.equal(request.expectedCash, 210)
          assert.equal(request.actualCash, 205)
          assert.equal(request.reason, 'Counted cash shortage')
          assert.equal(request.locationId, 1)
          assert.ok(request.requestKey.length >= 12)
          if (closingAttempts === 2) {
            savedClosing = request
            return route.abort()
          }
          assert.deepEqual(request, savedClosing, 'Reopening must reuse the original closing request')
          closingWrites++
          closedShift = { ...shift, closedAtUtc: '2026-11-23T08:00:00Z', closingExpectedCash: 210,
            closingActualCash: 205, variance: -5, closingReason: request.reason, closedByUserId: 10,
            closingRequestKey: request.requestKey }
          return route.abort()
        })
        await t.page.getByRole('tab', { name: 'Day Closing' }).click()
        await t.page.getByRole('button', { name: 'Review shift' }).click()
        await t.page.getByRole('button', { name: 'Cash In', exact: true }).click()
        await t.page.getByLabel('Cash In amount (INR)', { exact: true }).fill('10')
        await t.page.getByLabel('Cash movement reason').fill('Change float added')
        await t.page.getByRole('button', { name: 'Record cash movement' }).click()
        await t.page.getByRole('button', { name: 'Retry same cash movement' }).waitFor()
        await t.page.getByText(/Reconcile the original request before recording another movement/).waitFor()
        assert.equal(await t.page.getByRole('button', { name: 'Close shift', exact: true }).isDisabled(), true)
        await t.page.getByRole('button', { name: 'Back to shifts' }).click()
        await t.page.getByRole('button', { name: 'Review shift' }).click()
        await t.page.getByRole('button', { name: 'Retry same cash movement' }).click()
        await t.page.getByText('Cash movement #501 verified. Review the refreshed balance.').waitFor()
        await t.page.getByText('INR 210.00', { exact: true }).waitFor()
        await t.page.getByRole('button', { name: 'Cash Out', exact: true }).click()
        await t.page.getByLabel('Cash Out amount (INR)', { exact: true }).fill('10')
        await t.page.getByLabel('Cash movement reason').fill('Change float removed')
        await t.page.getByRole('button', { name: 'Record cash movement' }).click()
        await t.page.getByText('Cash movement #502 verified. Review the refreshed balance.').waitFor()
        await t.page.getByText('INR 200.00', { exact: true }).waitFor()
        assert.equal(movementWrites, 2)
        assert.equal(await t.page.evaluate(() => sessionStorage.getItem('cash-register-movement:10:1:101')), null)
        await t.page.getByRole('button', { name: 'View cash movements' }).click()
        const movementHistory = t.page.getByRole('region', { name: 'Cash movement history' })
        await movementHistory.getByRole('row').filter({ hasText: '#501' }).getByText('Change float added').waitFor()
        await movementHistory.getByRole('row').filter({ hasText: '#502' }).getByText('Change float removed').waitFor()
        assert.equal(await movementHistory.getByRole('row').count(), 3)
        await movementHistory.getByRole('button', { name: 'Hide cash movements' }).click()
        await t.page.getByLabel('Actual counted cash').fill('195')
        await t.page.getByRole('checkbox', { name: /I counted this shift/ }).check()
        assert.equal(await t.page.getByRole('button', { name: 'Close shift', exact: true }).isEnabled(), false)
        await t.page.getByLabel('Variance reason (required for differences)').fill('Counted cash shortage')
        await t.page.getByRole('checkbox', { name: /I counted this shift/ }).check()
        await t.page.getByRole('button', { name: 'Close shift', exact: true }).click()
        await t.page.getByText('Cash changed before closing. Review the refreshed summary and recount.').waitFor()
        await t.page.getByText('INR 210.00', { exact: true }).waitFor()
        assert.equal(await t.page.getByLabel('Actual counted cash').inputValue(), '')
        await t.page.getByLabel('Actual counted cash').fill('205')
        await t.page.getByLabel('Variance reason (required for differences)').fill('Counted cash shortage')
        await t.page.getByRole('checkbox', { name: /I counted this shift/ }).check()
        await t.page.getByRole('button', { name: 'Close shift', exact: true }).click()
        await t.page.getByRole('button', { name: 'Retry same closing' }).waitFor()
        await t.page.getByText(/Check register history before counting or recording again/).waitFor()
        const closingStorage = 'cash-register-closing:10:1:101'
        assert.deepEqual(await t.page.evaluate(key => JSON.parse(sessionStorage.getItem(key)), closingStorage), savedClosing)
        // Remount the detail screen, which must recover exactly the same persisted request.
        await t.page.getByRole('button', { name: 'Back to shifts' }).click()
        await t.page.getByRole('button', { name: 'Review shift' }).click()
        await t.page.getByRole('button', { name: 'Retry same closing' }).click()
        await t.page.getByText(/Check register history before counting or recording again/).waitFor()
        await t.page.getByRole('button', { name: 'Back to shifts' }).click()
        await t.page.getByLabel('Shifts', { exact: true }).selectOption('all')
        await t.page.getByRole('button', { name: 'View closing' }).click()
        await t.page.getByText('Saved closing verified in shift history.').waitFor()
        assert.equal(await t.page.evaluate(key => sessionStorage.getItem(key), closingStorage), null)
        await t.page.getByText(/Expected INR 210.00 · Counted INR 205.00 · Variance INR -5.00/).waitFor()
        assert.equal(await t.page.getByRole('button', { name: 'Close shift', exact: true }).count(), 0)
        await t.page.getByRole('button', { name: 'View cash movements' }).click()
        await t.page.getByRole('region', { name: 'Cash movement history' }).getByText('Change float removed').waitFor()
        assert.equal(await t.page.getByRole('button', { name: 'Cash In', exact: true }).count(), 0)
        assert.equal(closingWrites, 1)
        assert.equal(closingAttempts, 3)
        await t.page.getByRole('tab', { name: 'Sales', exact: true }).click()
        console.log('PASS owner register closing verifies shortage, persisted same-key retry, lost confirmation and immutable history')
      }
      if (label === 'Business Settings') {
        let subscriptionReads = 0
        await t.page.route('**/api/businesses/1/billing/checkout', route => {
          subscriptionReads++
          return response(route, 200, { enabled: true, available: false })
        })
        await t.page.getByRole('tab', { name: 'Subscription & billing', exact: true }).click()
        await t.page.getByText('No current subscription payment request.', { exact: true }).waitFor()
        assert.equal(subscriptionReads, 1)
      }
      if (shot) await t.screenshot(shot)
    }
    await t.check()
    await t.context.close()
    console.log('PASS owner released tabs keep one compact title')
  }

  {
    const t = await scenario('business-module-mobile', {
      role: 'Owner', hasProducts: true, width: 360, height: 780
    })
    await t.login()
    await t.page.getByRole('heading', { name: 'Business Dashboard', exact: true }).waitFor()
    await t.page.getByRole('button', { name: 'Open navigation' }).click()
    await t.page.locator('.app-sidebar .nav-entry').filter({ hasText: 'Products' }).first().click()
    await t.page.getByRole('heading', { name: 'Products', exact: true, level: 2 }).waitFor()
    assert.ok(await t.page.evaluate(() => document.documentElement.scrollWidth) <= 361,
      'Products tab must fit 360px viewport without horizontal overflow')
    await t.screenshot('BUS-06-products-compact-mobile-360')
    await t.check()
    await t.context.close()
    console.log('PASS mobile compact business module layout')
  }

  {
    // Managers may operate the store, but never receive owner financial KPIs
    // or owner-only navigation such as staff management and subscriptions.
    const t = await scenario('manager-role-boundary', {
      role: 'Manager', hasProducts: true, pendingApprovals: 3,
      cashSalesFixture: true, stockAlertsFixture: true
    })
    const ownerReportRequests = []
    t.page.on('request', request => {
      if (/\/(daily-report|business-receipts|outstanding-report)$/.test(new URL(request.url()).pathname)) ownerReportRequests.push(request.url())
    })
    // Defense-in-depth: a malformed response must not expose owner receipts.
    await t.page.route('**/api/businesses/1/dashboard', route => {
      const malformed = dashboard('Owner', true, 3, 1, 1, true, true)
      malformed.roleCode = 'Manager'
      return response(route, 200, malformed)
    })
    await t.login()
    await t.page.getByRole('heading', { name: 'Business Overview' }).waitFor()
    assert.equal(await t.page.locator('.business-kpi-card').count(), 0,
      'Manager must not see owner-only financial and approval KPI cards')
    assert.equal(await t.page.locator('.owner-finance-card').count(), 0)
    assert.equal(await t.page.locator('.owner-workspace').count(), 0)
    assert.deepEqual(ownerReportRequests, [], 'Manager must never request Owner-only report data')
    assert.equal(await t.page.getByRole('heading', { name: 'Recent Activity' }).count(), 0,
      'Manager must not see owner-only receipt totals')
    assert.equal(await t.page.getByRole('heading', { name: 'Attention Needed' }).count(), 0,
      'Manager must not see an empty owner-only attention panel')
    assert.equal(await t.page.getByRole('button', { name: 'Staff & Access' }).count(), 0)
    assert.equal(await t.page.getByRole('button', { name: 'Business Settings' }).count(), 0)
    assert.equal(await t.page.getByRole('button', { name: 'Sales & Returns' }).count(), 0)
    assert.equal(await t.page.getByRole('button', { name: 'Reports', exact: true }).count(), 0)
    assert.equal(await t.page.getByText('Subscription & billing').count(), 0)
    assert.equal(await t.page.getByRole('button', { name: /Open POS Checkout/ }).count(), 0,
      'POS must only be visible when enabled by the API')
    await t.page.locator('.app-sidebar .nav-entry').filter({ hasText: 'Inventory' }).click()
    await t.page.getByRole('heading', { name: 'Inventory', level: 2 }).waitFor()
    await t.check()
    await t.context.close()
    console.log('PASS Manager owner-only KPI, navigation and subscription isolation')
  }

  {
    const t = await scenario('multi-business', { role: 'Manager', multiple: true })
    await t.login()
    await t.page.getByRole('heading', { name: 'Choose a business' }).waitFor()
    assert.equal(await t.page.locator('.business-row').count(), 2)
    assert.equal(await t.page.getByText('Select an assigned business to continue.').count(), 0,
      'Business selector must not repeat obvious instructions')
    assert.equal(await t.page.getByRole('button', { name: 'Open Sample Retail as Manager' }).count(), 1,
      'Business choice must have an accessible name and role')
    await t.screenshot('multi-business-picker')
    const firstRowHeight = await t.page.locator('.business-row').first().evaluate(el => el.getBoundingClientRect().height)
    assert.ok(firstRowHeight <= 85, 'Business selector rows should stay compact')
    assert.equal(await t.page.getByRole('button', { name: /Create Business/i }).count(), 0, 'Owner/Manager cannot provision tenants here')
    await t.page.locator('.business-row').nth(1).click()
    await t.page.getByRole('heading', { name: 'Business Dashboard', exact: true }).waitFor()
    await t.page.locator('.workspace-identity strong').getByText('Second Retail').waitFor()
    await t.page.getByRole('button', { name: 'Switch Business' }).click()
    await t.page.getByRole('heading', { name: 'Choose a business' }).waitFor()
    await t.page.locator('.business-row').first().click()
    await t.page.locator('.workspace-identity strong').getByText('Sample Retail').waitFor()
    await t.check()
    await t.context.close()
    console.log('PASS multi-business select / manager workspace')
  }

  {
    const t = await scenario('multi-business-mobile', { role: 'Owner', multiple: true, width: 360, height: 780 })
    await t.login()
    await t.page.getByRole('heading', { name: 'Choose a business' }).waitFor()
    assert.equal(await t.page.locator('.business-row').count(), 2)
    assert.ok(await t.page.evaluate(() => document.documentElement.scrollWidth) <= 361,
      'BUS-03 chooser must fit at 360px')
    await t.screenshot('BUS-03-business-selector-mobile-360')
    await t.page.locator('.business-row').nth(1).click()
    await t.page.getByRole('heading', { name: 'Business Dashboard', exact: true }).waitFor()
    assert.equal((await t.page.locator('.workspace-identity strong').textContent())?.trim(), 'Second Retail')
    await t.check()
    await t.context.close()
    console.log('PASS BUS-03 responsive business selector and tenant navigation')
  }

  {
    const t = await scenario('BUS-04-one-location', { role: 'Owner', locationCount: 1 })
    await t.login()
    await t.page.getByRole('heading', { name: 'Business Dashboard', exact: true }).waitFor()
    await t.page.locator('.app-sidebar .nav-entry').filter({ hasText: 'Inventory' }).click()
    await t.page.getByRole('heading', { name: 'Inventory', level: 2 }).waitFor()
    assert.equal(await t.page.locator('#stock-location').count(), 0,
      'Single location must not show an unnecessary dropdown')
    await t.page.getByText('Main Shop', { exact: true }).last().waitFor()
    await t.check()
    await t.context.close()
    console.log('PASS BUS-04 single assigned location shown without redundant selector')
  }

  {
    const t = await scenario('BUS-04-two-locations', {
      role: 'Owner', locationCount: 2, hasProducts: true, width: 360, height: 780
    })
    await t.login()
    await t.page.getByRole('heading', { name: 'Business Dashboard', exact: true }).waitFor()
    await t.page.getByRole('button', { name: 'Open navigation' }).click()
    await t.page.locator('.app-sidebar .nav-entry').filter({ hasText: 'Inventory' }).click()
    await t.page.getByRole('heading', { name: 'Inventory', level: 2 }).waitFor()
    assert.equal(await t.page.locator('.workspace-identity').getByText('2 locations').count(), 1,
      'Multi-branch role context must not claim the first branch is active')
    const layout = () => t.page.locator('.retail-stock-list').evaluate(el => {
      const rect = el.getBoundingClientRect()
      return { width: rect.width, height: rect.height, scrollHeight: document.documentElement.scrollHeight }
    })
    await t.page.locator('#stock-search').waitFor()
    const before = await layout()
    await t.page.locator('#stock-location').click()
    const locationDialog = t.page.getByRole('dialog', { name: 'Select stock location' })
    await locationDialog.getByRole('columnheader', { name: 'Code' }).waitFor()
    assert.deepEqual(await layout(), before, 'Location lookup must not resize inventory')
    const bounds = await locationDialog.boundingBox()
    assert.ok(bounds.x >= 0 && bounds.x + bounds.width <= 360 && bounds.y >= 0 && bounds.y + bounds.height <= 780)
    await t.page.locator('#stock-location-search-option-2').click()
    await t.page.waitForFunction(() => document.querySelector('#stock-location')?.getAttribute('data-selected-id') === '2')
    assert.ok(t.stockPaths.some(path => path.endsWith('/locations/2')),
      'Stock fetch must use selected authorized location')
    assert.ok(await t.page.evaluate(() => document.documentElement.scrollWidth) <= 361,
      'Location selector must fit 360px')
    await t.screenshot('BUS-04-stock-location-mobile-360')
    await t.check()
    await t.context.close()
    console.log('PASS BUS-04 authorized multi-location stock scope mobile')
  }

  {
    const t = await scenario('BUS-06-products-real-fixture', {
      role: 'Owner', hasProducts: true, productsFixture: true
    })
    await t.login()
    await t.page.locator('.app-sidebar .nav-entry').filter({ hasText: 'Products' }).first().click()
    await t.page.getByRole('heading', { name: 'Products', level: 2 }).waitFor()
    await t.page.getByText('Blue Shirt').waitFor()
    await t.page.getByText('Red Bag').waitFor()
    assert.equal(await t.page.locator('.business-record-table tbody tr').count(), 2)
    assert.equal(await t.page.locator('.masters-pages').count(), 0,
      'Do not display a pagination bar when all products fit one page')
    assert.equal(await t.page.locator('#product-filter-subgroup').count(), 0,
      'Do not render subgroup before a group is selected')
    assert.equal(await t.page.locator('#product-filter-category').count(), 0,
      'Do not render category before a subgroup is selected')
    await t.screenshot('BUS-06-products-list-desktop')
    await t.page.locator('#product-filter-status').selectOption('inactive')
    await t.page.waitForFunction(() => {
      const rows = document.querySelectorAll('.business-record-table tbody tr')
      return rows.length === 1 && rows[0].textContent.includes('Red Bag')
    })
    assert.equal(await t.page.locator('.business-record-table tbody tr').count(), 1,
      'Inactive status must filter actual records')
    await t.page.locator('#product-filter-status').selectOption('all')
    await t.page.locator('#product-filter-group').click()
    await t.page.locator('#product-filter-group-search-option-2').click()
    await t.page.waitForFunction(() => {
      const rows = document.querySelectorAll('.business-record-table tbody tr')
      return rows.length === 1 && rows[0].textContent.includes('Blue Shirt')
    })
    assert.equal(await t.page.locator('.business-record-table tbody tr').count(), 1,
      'Category selection must filter records')
    assert.equal(await t.page.locator('#product-filter-subgroup').count(), 1,
      'Subgroup selection becomes available after group selection')
    await t.page.locator('#product-filter-group').click()
    await t.page.locator('#product-filter-group-search-option-0').click()
    assert.equal(await t.page.locator('#product-filter-subgroup').count(), 0)
    await t.page.locator('#product-search').fill('BLUE-11')
    await t.page.getByRole('button', { name: 'Search', exact: true }).click()
    await t.page.waitForFunction(() => {
      const rows = document.querySelectorAll('.business-record-table tbody tr')
      return rows.length === 1 && rows[0].textContent.includes('Blue Shirt')
    })
    assert.equal(await t.page.locator('.business-record-table tbody tr').count(), 1,
      'SKU search must filter server results')
    await t.page.getByRole('button', { name: 'Add Product' }).click()
    await t.page.getByRole('heading', { name: 'New product' }).waitFor()
    await t.page.getByRole('button', { name: 'Cancel' }).click()
    await t.page.getByRole('heading', { name: 'Products', level: 2 }).waitFor()
    await t.check()
    await t.context.close()
    console.log('PASS BUS-06 product list, filters, search, create/cancel and truthful pagination')
  }

  {
    const t = await scenario('BUS-06-products-mobile-fixture', {
      role: 'Owner', hasProducts: true, productsFixture: true, width: 360, height: 780
    })
    await t.login()
    await t.page.getByRole('button', { name: 'Open navigation' }).click()
    await t.page.locator('.app-sidebar .nav-entry').filter({ hasText: 'Products' }).first().click()
    await t.page.getByText('Blue Shirt').waitFor()
    assert.ok(await t.page.evaluate(() => document.documentElement.scrollWidth) <= 361,
      'Products listing should not overflow the 360px page')
    assert.equal(await t.page.getByRole('columnheader', { name: 'Sale price' }).isVisible(), true,
      'Sale price must remain visible without horizontal swiping')
    assert.equal(await t.page.getByRole('columnheader', { name: 'Action' }).isVisible(), true,
      'Edit action must remain visible without horizontal swiping')
    assert.equal(await t.page.getByRole('columnheader', { name: 'SKU / barcode' }).isVisible(), false,
      'SKU moves below product name on mobile')
    const filterWidth = await t.page.locator('#product-filter-status').evaluate(el => el.getBoundingClientRect().width)
    assert.ok(filterWidth > 245, 'Status filter must remain readable at 360px')
    assert.equal(await t.page.getByText('Active', { exact: true }).count() > 0, true)
    await t.screenshot('BUS-06-products-list-mobile-360')
    await t.check()
    await t.context.close()
    console.log('PASS BUS-06 product list at 360px mobile')
  }

  {
    const t = await scenario('cashier', { role: 'Cashier' })
    await t.login()
    await t.page.locator('.pos-shell').waitFor()
    assert.equal(await t.page.locator('.pos-topbar-store strong').evaluate(el =>
      getComputedStyle(el).color), 'rgb(255, 255, 255)',
      'POS dark header labels remain pure white')
    await t.page.getByText('Loading products…').waitFor({ state: 'hidden' })
    await t.screenshot('cashier-pos-workspace')
    assert.equal(await t.page.locator('.app-sidebar').count(), 0,
      'cashier POS must not show business/admin sidebar')
    await t.check()
    await t.context.close()
    console.log('PASS cashier direct POS / no admin sidebar')
  }

  {
    const t = await scenario('platform', { role: 'Platform' })
    await t.page.route('**/api/platform/overview?*', route => {
      const months = Number(new URL(route.request().url()).searchParams.get('months'))
      return response(route, 200, { ...overview, totalBusinesses: 1, totalCustomers: 1,
        activeTrials: 1, businessesByPlan: [{ planCode: 'STARTER', businessCount: 1 }],
        businessGrowth: Array.from({ length: months }, (_, i) => ({
          year: 2026, month: i + 1, businessesCreated: i === months - 1 ? 1 : 0
        })) })
    })
    await t.login()
    await t.page.locator('.platform-shell').waitFor()
    await t.page.getByText('SUPER ADMIN MODULES').waitFor()
    await t.page.getByRole('img', { name: 'Monthly businesses created' }).waitFor()
    const growthAxis = t.page.locator('.platform-growth-chart > g > text[text-anchor="end"]')
    assert.deepEqual(await growthAxis.allTextContents(), ['0', '1', '2'])
    await t.page.getByLabel('Business growth period').selectOption('12')
    await t.page.getByText('Verified new businesses · Last 12 months').waitFor()
    assert.equal(await t.page.locator('.platform-growth-chart circle').count(), 12)
    assert.equal(await t.page.getByRole('button', { name: 'Licenses', exact: true }).count(), 0)
    assert.equal(await t.page.getByRole('heading', { name: 'Quick Stats', exact: true }).count(), 0)
    assert.equal(await t.page.locator('.platform-shell .app-sidebar .nav-entry').first()
      .evaluate(el => getComputedStyle(el).color), 'rgb(255, 255, 255)',
      'Super Admin dark sidebar labels remain pure white')
    const platformCardHeights = await t.page.locator('.platform-metric-grid > .platform-metric')
      .evaluateAll(cards => cards.map(card => card.getBoundingClientRect().height))
    if (platformCardHeights.length > 1)
      assert.ok(Math.max(...platformCardHeights) - Math.min(...platformCardHeights) <= 1,
        'Super Admin metric tiles in the same row must align')
    await t.screenshot('platform-super-admin-workspace')
    await t.check()
    await t.context.close()
    console.log('PASS Super Admin destination')
  }

  for (const width of [360, 768, 1366]) {
    const t = await scenario('platform-overview-responsive-' + width, { role: 'Platform', width, height: 900 })
    let failOverview = true
    await t.page.route('**/api/platform/overview?*', route => {
      if (failOverview) return response(route, 503, { message: 'Temporary dashboard outage' })
      return response(route, 200, { ...overview, totalBusinesses: 1, totalCustomers: 1,
        activeTrials: 1, businessesByPlan: [{ planCode: 'STARTER', businessCount: 1 }] })
    })
    await t.page.route('**/api/platform/businesses?*', route => response(route, 200, {
      items: [], total: 0, page: 1, pageSize: 20
    }))
    await t.login()
    await t.page.getByText('Unable to load the platform dashboard. Please retry.').waitFor()
    failOverview = false
    await t.page.getByRole('button', { name: 'Retry', exact: true }).click()
    await t.page.getByRole('button', { name: 'View active trials', exact: true }).waitFor()
    assert.equal(await t.page.locator('.platform-metric-grid > .platform-metric').count(), 5)
    const overflow = await t.page.evaluate(() => ({
      viewport: window.innerWidth, document: document.documentElement.scrollWidth,
      elements: Array.from(document.querySelectorAll('.platform-dashboard *')).filter(el => {
        const box = el.getBoundingClientRect()
        return box.width && box.right > window.innerWidth + 1
      }).slice(0, 12).map(el => ({ tag: el.tagName, className: el.getAttribute('class'),
        right: Math.round(el.getBoundingClientRect().right) }))
    }))
    assert.ok(overflow.document <= overflow.viewport + 1,
      'Super Admin dashboard should not overflow viewport at ' + width + 'px: ' + JSON.stringify(overflow))
    await t.screenshot('platform-overview-responsive-' + width)
    await t.page.getByRole('button', { name: 'View active trials', exact: true }).click()
    const filter = t.page.getByLabel('Filter by subscription status')
    await filter.waitFor()
    assert.equal(await filter.inputValue(), 'Trial')
    await t.check()
    await t.context.close()
    console.log('PASS Super Admin dashboard retry, viewport and trial drill-down at ' + width + 'px')
  }

  {
    const t = await scenario('global-master-admin', { role: 'Platform', globalCatalogueEnabled: true })
    const records = []
    await t.page.route('**/api/platform/global-products?*', route => response(route, 200, { items: [], nextAfterId: null }))
    await t.page.route('**/api/platform/global-masters/categories*', route => {
      if (route.request().method() === 'POST') {
        const body = route.request().postDataJSON()
        const item = { id: 1, name: body.name, path: body.name, parentId: null, code: null, isActive: true }
        records.push(item)
        return response(route, 201, { id: item.id })
      }
      return response(route, 200, { items: records, nextAfterId: null })
    })
    await t.login()
    await t.page.locator('.platform-shell .app-sidebar').getByRole('button', { name: 'Global Products', exact: true }).click()
    await t.page.getByRole('button', { name: 'Global Masters', exact: true }).click()
    await t.page.getByRole('button', { name: 'Add Group', exact: true }).click()
    await t.page.locator('#global-master-name').fill('Browser Global Group')
    await t.page.getByRole('button', { name: 'Save Master', exact: true }).click()
    await t.page.getByRole('cell', { name: 'Browser Global Group', exact: true }).waitFor()
    assert.equal(records.length, 1)
    await t.screenshot('global-master-admin')
    await t.check()
    await t.context.close()
    console.log('PASS Super Admin global master create and list UI (mocked API)')
  }

  {
    const t = await scenario('starter-template-admin', { role: 'Platform', globalCatalogueEnabled: true })
    const saved = []
    await t.page.route('**/api/platform/global-products?*', route => response(route, 200, {
      items: [{ id: 101, name: 'Starter Product A', barcode: null, brand: 'QA', category: 'Grocery', packSize: '1', unit: 'PCS', isActive: true, revision: 1 }],
      nextAfterId: null
    }))
    await t.page.route('**/api/platform/starter-templates**', route => {
      if (route.request().method() === 'POST') {
        const body = route.request().postDataJSON()
        saved.push(body)
        return response(route, 201, { id: 1, revision: 1 })
      }
      return response(route, 200, { items: saved.map(item => ({ id: 1, name: item.name, isActive: true, revision: 1, productCount: item.productIds.length })), nextAfterId: null })
    })
    await t.login()
    await t.page.locator('.platform-shell .app-sidebar').getByRole('button', { name: 'Global Products', exact: true }).click()
    await t.page.getByRole('button', { name: 'Starter Templates', exact: true }).click()
    await t.page.getByRole('button', { name: 'Add Template', exact: true }).click()
    await t.page.getByLabel('Template name *', { exact: true }).fill('QA Starter Template')
    await t.page.getByLabel('Search catalogue products').fill('Starter')
    await t.page.getByRole('button', { name: 'Search', exact: true }).click()
    await t.page.getByRole('checkbox', { name: 'Select Starter Product A', exact: true }).check()
    await t.page.getByRole('button', { name: 'Save Template', exact: true }).click()
    await t.page.getByRole('button', { name: /QA Starter Template/ }).waitFor()
    assert.equal(saved.length, 1)
    assert.deepEqual(saved[0].productIds, [101])
    await t.screenshot('starter-template-admin')
    await t.check()
    await t.context.close()
    console.log('PASS Super Admin starter template product selection and save UI (mocked API)')
  }

  {
    const t = await scenario('platform-live-release-maintenance-and-notices', { role: 'Platform' })
    let typeState = 'Available', typeRevision = 0
    let moduleState = 'Available', moduleRevision = 0
    const maintenance = [], announcements = []
    let policyWrites = 0
    await t.page.route('**/api/platform/business-type-controls', route =>
      response(route, 200, [{
        id: 1, code: 'RETAIL', name: 'General Retail Shop', isSupported: true,
        releaseState: typeState, releaseRevision: typeRevision,
        canProvision: typeState === 'Available'
      }]))
    await t.page.route('**/api/platform/business-type-controls/RETAIL/release', route => {
      const input = route.request().postDataJSON()
      assert.equal(input.expectedRevision, typeRevision)
      assert.equal(input.reason, 'Pause new retail signups during upgrade')
      typeState = input.state
      typeRevision++
      policyWrites++
      return response(route, 200, { releaseState: typeState, releaseRevision: typeRevision })
    })
    await t.page.route('**/api/platform/module-controls', route =>
      response(route, 200, [{
        code: 'CATALOG', name: 'Catalog & Products', installed: true,
        releaseState: moduleState, revision: moduleRevision, canOperate: moduleState === 'Available'
      }, {
        code: 'POS', name: 'POS Cash Sales', installed: false,
        releaseState: 'Under Construction', revision: 0, canOperate: false
      }]))
    await t.page.route('**/api/platform/module-controls/CATALOG/release', route => {
      const input = route.request().postDataJSON()
      assert.equal(input.expectedRevision, moduleRevision)
      assert.equal(input.reason, 'Pause catalog writes for coordinated release')
      moduleState = input.state
      moduleRevision++
      policyWrites++
      return response(route, 200, { releaseState: moduleState, revision: moduleRevision })
    })
    await t.page.route('**/api/platform/maintenance', route => {
      if (route.request().method() === 'GET') return response(route, 200, maintenance)
      const input = route.request().postDataJSON()
      assert.equal(input.mode, 'ReadOnly')
      assert.ok(input.startUtc.endsWith('Z'), 'Maintenance schedule must use UTC')
      assert.ok(Date.parse(input.endUtc) > Date.parse(input.startUtc))
      maintenance.push({
        id: 91, ...input, isCancelled: false, createdAtUtc: new Date().toISOString()
      })
      return response(route, 201, maintenance.at(-1))
    })
    await t.page.route('**/api/platform/announcements', route => {
      if (route.request().method() === 'GET') return response(route, 200, announcements)
      const input = route.request().postDataJSON()
      assert.equal(input.level, 'Warning')
      announcements.push({
        id: 92, ...input, isArchived: false, createdAtUtc: new Date().toISOString()
      })
      return response(route, 201, announcements.at(-1))
    })
    await t.page.route('**/api/public/platform-availability', route =>
      response(route, 200, {
        serverTimeUtc: new Date().toISOString(),
        maintenance: maintenance[0] ?? null,
        announcements
      }))
    await t.login()
    await t.page.locator('.platform-shell .app-sidebar .nav-entry')
      .filter({ hasText: 'Platform Settings' }).click()
    assert.equal(await t.page.getByRole('tab').count(), 4, 'Only working platform settings tabs remain')
    assert.equal(await t.page.getByRole('tab', { name: 'Business Types' }).getAttribute('aria-selected'), 'true')
    await t.page.locator('#release-type-status').selectOption('Paused')
    await t.page.locator('#release-type-reason').fill('Pause new retail signups during upgrade')
    await t.page.getByRole('button', { name: 'Apply release policy' }).click()
    await t.page.getByText('release policy saved and audited.', { exact: false }).waitFor()
    assert.equal(typeState, 'Paused')
    await t.page.getByText('Current: Paused', { exact: true }).waitFor()
    assert.ok(await t.page.getByRole('button', { name: 'Apply release policy' }).isDisabled())
    await t.page.getByRole('tab', { name: 'Modules & Access' }).click()
    await t.page.locator('#release-module-status').selectOption('Paused')
    await t.page.locator('#release-module-reason').fill('Pause catalog writes for coordinated release')
    await t.page.getByRole('button', { name: 'Apply module policy' }).click()
    await t.page.getByText('New writes now follow the published state.', { exact: false }).waitFor()
    assert.equal(policyWrites, 2)
    await t.page.getByText('Current: Paused', { exact: true }).waitFor()
    assert.ok(await t.page.getByRole('button', { name: 'Apply module policy' }).isDisabled())
    await t.page.getByRole('tab', { name: 'Maintenance' }).click()
    await t.page.locator('#maintenance-mode').selectOption('ReadOnly')
    const local = date => new Date(date.getTime() - date.getTimezoneOffset() * 60000)
      .toISOString().slice(0, 16)
    await t.page.locator('#maintenance-start').fill(local(new Date(Date.now() + 5 * 60000)))
    await t.page.locator('#maintenance-end').fill(local(new Date(Date.now() + 35 * 60000)))
    await t.page.locator('#maintenance-reason').fill('Scheduled read-only update approved by operator')
    await t.page.getByRole('button', { name: 'Schedule maintenance' }).click()
    await t.page.getByText('Maintenance window scheduled, verified and audited.', { exact: false }).waitFor()
    assert.equal(maintenance.length, 1)
    await t.page.getByLabel('Maintenance window history').getByText('ReadOnly · Scheduled', { exact: true }).waitFor()
    await t.page.getByRole('tab', { name: 'Announcements' }).click()
    await t.page.locator('#notice-severity').selectOption('Warning')
    await t.page.locator('#notice-start').fill(local(new Date(Date.now() + 5 * 60000)))
    await t.page.locator('#notice-end').fill(local(new Date(Date.now() + 35 * 60000)))
    await t.page.locator('#notice-reason').fill('Publish visitor update after operator review')
    await t.page.getByRole('button', { name: 'Publish announcement' }).click()
    await t.page.getByText('Announcement published, verified and audited.', { exact: false }).waitFor()
    assert.equal(announcements.length, 1)
    await t.page.getByLabel('Announcement history').getByText('Warning · Scheduled', { exact: false }).waitFor()
    await t.screenshot('SA-33-platform-controls')
    await t.check()
    await t.context.close()
    console.log('PASS Super Admin live type, module, maintenance and notice controls')
  }

  {
    const t = await scenario('platform-mfa-setup', { role: 'Platform', verified: false })
    await t.login()
    await t.page.getByRole('heading', { name: 'Secure your Super Admin account' }).waitFor()
    await t.screenshot('platform-mfa-setup')
    await t.check()
    await t.context.close()
    console.log('PASS Super Admin MFA setup required')
  }

  {
    const t = await scenario('platform-mfa-challenge', { role: 'Platform', challenge: true })
    await t.login()
    await t.page.getByRole('heading', { name: 'Verify your sign in' }).waitFor()
    await t.page.getByLabel('6-digit authenticator code').fill('123456')
    await t.page.getByRole('button', { name: 'Verify and sign in' }).click()
    await t.page.locator('.platform-shell').waitFor()
    await t.check()
    await t.context.close()
    console.log('PASS Super Admin MFA challenge')
  }

  {
    const t = await scenario('platform-bad-password', { role: 'Platform', badPassword: true })
    await t.login()
    await t.page.getByRole('alert').getByText('Incorrect email or password.').waitFor()
    assert.equal(await t.page.locator('.platform-shell').count(), 0, 'Failed login cannot enter platform')
    await t.login()
    await t.page.locator('.platform-shell').waitFor()
    await t.check()
    await t.context.close()
    console.log('PASS AUTH-02 invalid password then successful login')
  }

  {
    const t = await scenario('platform-password-lockout', { role: 'Platform', lockedPassword: true })
    await t.login()
    await t.page.getByRole('alert').getByText('Account temporarily locked. Try again later.').waitFor()
    assert.equal(await t.page.locator('.platform-shell').count(), 0)
    await t.check()
    await t.context.close()
    console.log('PASS AUTH-02 rate-limit / lockout response')
  }

  {
    const t = await scenario('platform-invalid-mfa', {
      role: 'Platform', challenge: true, badMfa: true, width: 360, height: 780
    })
    await t.login()
    await t.page.getByRole('heading', { name: 'Verify your sign in' }).waitFor()
    assert.equal(await t.page.locator('.platform-shell').count(), 0, 'MFA cannot be skipped')
    const input = t.page.getByLabel('6-digit authenticator code')
    await input.fill('abcdef')
    assert.equal(await input.evaluate(element => element.checkValidity()), false,
      'Authenticator challenge must reject malformed text before submission')
    await input.fill('123456')
    await t.screenshot('AUTH-02-mfa-challenge-mobile')
    const width = await t.page.evaluate(() => document.documentElement.scrollWidth)
    assert.ok(width <= 361, 'MFA challenge should fit 360px mobile viewport')
    await t.page.getByRole('button', { name: 'Verify and sign in' }).click()
    await t.page.getByRole('alert').getByText('Invalid code or expired verification session. Please sign in again if needed.').waitFor()
    assert.equal(await t.page.locator('.platform-shell').count(), 0, 'Invalid MFA cannot enter platform')
    await input.fill('654321')
    await t.page.getByRole('button', { name: 'Verify and sign in' }).click()
    await t.page.locator('.platform-shell').waitFor()
    assert.equal(t.state.lastMfaRequest.code, '654321')
    await t.check()
    await t.context.close()
    console.log('PASS AUTH-02 MFA validation, invalid retry, mobile fit and authorization gate')
  }

  {
    const t = await scenario('platform-mfa-reset-and-recovery', { role: 'Platform', challenge: true })
    await t.login()
    await t.page.getByRole('heading', { name: 'Verify your sign in' }).waitFor()
    await t.page.getByRole('button', { name: 'Use a recovery code' }).click()
    await t.page.getByLabel('Recovery code').fill('recovery-12345')
    await t.page.getByRole('button', { name: 'Back to password sign in' }).click()
    await t.login()
    await t.page.getByLabel('6-digit authenticator code').waitFor()
    await t.page.getByRole('button', { name: 'Use a recovery code' }).click()
    await t.page.getByLabel('Recovery code').fill('recovery-67890')
    assert.equal(await t.page.getByLabel('Recovery code').getAttribute('type'), 'password',
      'Recovery codes should not be visible on screen by default')
    await t.screenshot('AUTH-02-recovery-code-desktop')
    await t.page.getByRole('button', { name: 'Verify and sign in' }).click()
    await t.page.locator('.platform-shell').waitFor()
    assert.equal(t.state.lastMfaRequest.recoveryCode, 'recovery-67890')
    assert.equal(t.state.lastMfaRequest.code, null)
    await t.check()
    await t.context.close()
    console.log('PASS AUTH-02 recovery code, back and fresh MFA mode')
  }

  for (const width of [1366, 360]) {
    const setup = await scenario('opening-stock-setup-' + width, { role: 'Owner', width })
    let hasInitializedStock = false
    await setup.page.route('**/api/businesses/1/dashboard', route => response(route, 200, {
      ...dashboard('Owner', true), hasInitializedStock
    }))
    await setup.login()
    const checklist = setup.page.getByRole('region', { name: 'Complete store setup' })
    await checklist.getByText('First product added', { exact: true }).waitFor()
    assert.equal(await checklist.locator('ol li').count(), 2, 'Owner setup should prioritize product and opening stock')
    await checklist.getByRole('button', { name: 'Review categories & units (optional)' }).waitFor()
    await checklist.getByRole('button', { name: 'Record opening stock' }).click()
    await setup.page.getByRole('heading', { name: 'Inventory', exact: true }).waitFor()
    hasInitializedStock = true
    if (width === 360) await setup.page.getByRole('button', { name: 'Open navigation' }).click()
    await setup.page.locator('.app-sidebar').getByRole('button', { name: 'Dashboard', exact: true }).click()
    await setup.page.getByRole('heading', { name: 'Business Dashboard', exact: true }).waitFor()
    await checklist.waitFor({ state: 'hidden' })
    await setup.check()
    await setup.context.close()
    console.log('PASS BUS-02 opening stock setup and dashboard refresh at ' + width + 'px')
  }

  for (const width of [1366, 360]) {
    const t = await scenario('provisioning-eligibility-' + width, { role: 'Platform', width })
    const block = {
      code: 'MODULE_NOT_AVAILABLE',
      message: 'Required module CATALOG is not available for new businesses.'
    }
    let eligible = false
    let trialDays = 14
    await t.page.route('**/api/platform/provisioning-eligibility', route => response(route, 200, {
      types: eligible ? [{ id: 1, code: 'RETAIL', name: 'Retail' }] : [],
      subtypes: eligible ? [{ id: 1, businessTypeId: 1, code: 'RET-01', name: 'Kirana Store' },
        { id: 2, businessTypeId: 1, code: 'RET-02', name: 'Supermarket' }] : [],
      block: eligible ? null : block,
      trialDays
    }))
    await t.page.route('**/api/business-markets', route => response(route, 200, [
      { code: 'IN', name: 'India', currencies: ['INR'], timeZones: ['Asia/Kolkata'] }
    ]))
    await t.login()
    {
      await t.page.route('**/api/platform/business-type-controls', route => response(route, 200, [
        { id: 1, code: 'RETAIL', name: 'Retail' }
      ]))
      await t.page.route('**/api/platform/businesses?*', route => {
        const query = new URL(route.request().url()).searchParams
        const matches = query.get('ownerEmail') === 'owner@example.test' &&
          query.get('businessTypeId') === '1' && query.get('page') === '1'
        const items = matches ? [{
          id: 42, name: 'Matching Retail', ownerEmail: 'owner@example.test',
          typeName: 'Retail', countryCode: 'IN', planCode: 'STARTER', directoryStatus: 'Trial',
          createdAtUtc: '2026-11-23T23:45:00Z'
        }] : []
        return response(route, 200, { items, total: items.length, page: 1, pageSize: 20 })
      })
      const statusFilter = width === 1366 ? 'Trial' : 'TrialExpired'
      const trialDirectoryRequest = t.page.waitForRequest(request => {
        const url = new URL(request.url())
        return url.pathname === '/api/platform/businesses' && url.searchParams.get('status') === statusFilter
      })
      await t.page.getByRole('button', { name: width === 1366 ? 'View active trials' : 'View expired trials' }).click()
      await trialDirectoryRequest
      assert.equal(await t.page.getByLabel('Filter by subscription status').inputValue(), statusFilter)
      await t.page.getByRole('button', { name: 'Clear', exact: true }).click()
      await t.page.getByLabel('Filter by owner email').fill('owner@example.test')
      await t.page.getByLabel('Filter by business type').selectOption('1')
      await t.page.getByRole('button', { name: 'Search', exact: true }).click()
      const row = t.page.getByRole('row').filter({ hasText: 'Matching Retail' })
      await t.page.getByRole('columnheader', { name: 'Created (UTC)' }).waitFor()
      const created = row.locator('time')
      assert.equal(await created.getAttribute('datetime'), '2026-11-23T23:45:00Z')
      assert.equal(await created.textContent(), await t.page.evaluate(() =>
        new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeZone: 'UTC' })
          .format(new Date('2026-11-23T23:45:00Z'))))
      await created.scrollIntoViewIfNeeded()
      await t.screenshot('SA-03-directory-created-' + width)
      await t.page.route('**/api/platform/businesses/42', route => response(route, 200, {
        id: 42, name: 'Matching Retail', ownerEmail: 'owner@example.test', typeName: 'Retail',
        countryCode: 'IN', currencyCode: 'INR', timeZoneId: 'Asia/Kolkata', locationCount: 2,
        primaryLocationName: 'Main Shop', planCode: 'STARTER', subscriptionStatus: 'Active',
        accessStatus: 'Inactive', paidPlanVersionId: 17, paidPlanVersion: 2,
        paidStartsAtUtc: '2026-10-23T23:45:00Z', paidEndsAtUtc: '2026-11-23T23:45:00Z'
      }))
      await row.getByRole('button', { name: 'View details for Matching Retail' }).click()
      const details = t.page.getByRole('region', { name: 'Business details' })
      await details.getByText('Main Shop', { exact: true }).waitFor()
      for (const [label, value] of [
        ['Locations', '2'], ['Paid plan version', '2'], ['Subscription', 'Inactive']
      ]) {
        const field = details.locator('dl > div').filter({ has: t.page.getByText(label, { exact: true }) })
        assert.equal(await field.locator('dd').textContent(), value)
      }
      const paidEnd = details.locator('dl > div').filter({ hasText: 'Paid period ends' }).locator('dd')
      assert.equal(await paidEnd.textContent(), await t.page.evaluate(() =>
        new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'short', timeZone: 'Asia/Kolkata' })
          .format(new Date('2026-11-23T23:45:00Z'))))
      await t.screenshot('SA-09-business-details-' + width)
      const reasonForStatusChange = 'Confirmed subscription status review'
      const statusChanges = []
      await t.page.route('**/api/platform/businesses/42/subscription-status', route => {
        statusChanges.push(route.request().postDataJSON())
        return statusChanges.length === 1
          ? response(route, 200, { status: 'Suspended', accessStatus: 'Suspended', auditId: 71 })
          : response(route, 200, { status: 'Active', accessStatus: 'Inactive', auditId: 72 })
      })
      for (const action of ['Suspend', 'Reactivate']) {
        await t.page.getByRole('button', { name: action + ' Subscription', exact: true }).click()
        const change = t.page.getByRole('region', { name: 'Confirm subscription status change' })
        await change.getByLabel(/Reason for/).fill(reasonForStatusChange)
        await change.getByRole('button', { name: 'Confirm ' + action }).click()
        await t.page.getByRole('status').filter({ hasText: action === 'Suspend'
          ? 'Subscription suspended. Audit event #71'
          : 'Suspension lifted. Business access remains unavailable outside the valid subscription period. Audit event #72' }).waitFor()
      }
      assert.deepEqual(statusChanges, [
        { action: 'Suspend', expectedStatus: 'Active', reason: reasonForStatusChange },
        { action: 'Reactivate', expectedStatus: 'Suspended', reason: reasonForStatusChange }
      ])
      await t.page.getByRole('button', { name: 'All businesses' }).click()
      const trialEnd = new Date(Date.now() + 86400000).toISOString()
      await t.page.route('**/api/platform/businesses/42', route => response(route, 200, {
        id: 42, name: 'Matching Retail', timeZoneId: 'Asia/Kolkata', locationCount: 2,
        subscriptionStatus: 'Trial', accessStatus: 'Trial', trialEndsAtUtc: trialEnd
      }))
      await row.getByRole('button', { name: 'View details for Matching Retail' }).click()
      await t.page.getByRole('button', { name: 'Extend Trial', exact: true }).click()
      const extension = t.page.getByRole('region', { name: 'Extend trial' })
      await extension.getByText(/Current expiry is .*Asia\/Kolkata/).waitFor()
      await extension.getByText(/Estimated new expiry is .*Asia\/Kolkata/).waitFor()
      await extension.getByLabel('Additional days').fill('31')
      assert.equal(await extension.getByText(/Estimated new expiry is/).count(), 0)
      const confirmExtension = extension.getByRole('button', { name: 'Confirm Trial Extension' })
      const reason = 'Approved extension for store setup'
      await extension.getByLabel('Reason for extension').fill(reason)
      assert.equal(await confirmExtension.isDisabled(), true)
      await extension.getByLabel('Additional days').fill('2.5')
      assert.equal(await confirmExtension.isDisabled(), true)
      await extension.getByLabel('Additional days').fill('2')
      const confirmedExpiry = new Date(Date.parse(trialEnd) + 2 * 86400000).toISOString()
      let extensionRequest
      await t.page.route('**/api/platform/businesses/42/extend-trial', route => {
        extensionRequest = route.request().postDataJSON()
        return response(route, 200, { trialEndsAtUtc: confirmedExpiry, auditId: 73 })
      })
      await confirmExtension.click()
      await t.page.getByRole('status').filter({ hasText: 'Audit event #73 recorded.' }).waitFor()
      assert.deepEqual(extensionRequest, { additionalDays: 2, expectedTrialEndsAtUtc: trialEnd, reason })
      const trialExpiry = details.locator('dl > div').filter({ hasText: 'Trial end' }).locator('dd')
      assert.equal(await trialExpiry.textContent(), await t.page.evaluate(date =>
        new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'short', timeZone: 'Asia/Kolkata' })
          .format(new Date(date)), confirmedExpiry))
      await t.page.route('**/api/platform/audit?*', route => {
        const params = new URL(route.request().url()).searchParams
        const event = {
          id: 73, actorUserId: 10, action: 'Subscription.TrialExtended', targetType: 'Business',
          targetId: 42, reason, previousValue: trialEnd, newValue: confirmedExpiry,
          createdAtUtc: '2026-11-23T12:00:00Z'
        }
        const items = [{ ...event, id: 74, actorUserId: 11, action: 'PlatformOwner.SignIn' }, event]
          .filter(item => (!params.has('eventId') || params.get('eventId') === String(item.id)) &&
            (!params.has('actorUserId') || params.get('actorUserId') === String(item.actorUserId)))
        return response(route, 200, { items, total: items.length, page: 1, pageSize: 20 })
      })
      await t.page.getByRole('button', { name: 'View audit event' }).click()
      await t.page.getByText('Showing audit event #73').waitFor()
      const auditRow = t.page.getByRole('row').filter({ hasText: 'Event #73' })
      await auditRow.getByText('View details', { exact: true }).click()
      await auditRow.getByText(reason, { exact: true }).waitFor()
      assert.equal(await t.page.getByText('Event #74', { exact: true }).count(), 0)
      await t.page.getByRole('button', { name: 'Show all events' }).click()
      await t.page.getByText('Event #74', { exact: true }).waitFor()
      await t.page.getByRole('button', { name: 'Filter by actor #10', exact: true }).click()
      await t.page.getByText('Event #74', { exact: true }).waitFor({ state: 'hidden' })
      await t.page.getByText('Event #73', { exact: true }).waitFor()
      await t.page.getByRole('button', { name: 'Clear actor #10', exact: true }).click()
      await t.page.getByText('Event #74', { exact: true }).waitFor()
      const lookup = t.page.getByLabel('Audit event ID')
      await lookup.fill('7.3')
      assert.equal(await t.page.getByRole('button', { name: 'Find event' }).isDisabled(), true)
      await lookup.fill('73')
      await lookup.press('Enter')
      await t.page.getByText('Showing audit event #73').waitFor()
      await t.page.getByText('Event #73', { exact: true }).waitFor()
      assert.equal(await t.page.getByText('Event #74', { exact: true }).count(), 0)
      console.log('PASS SA-41 exact audit event, actor filter and full history at ' + width + 'px')
      if (width === 360) await t.page.getByRole('button', { name: 'Open navigation' }).click()
      await t.page.locator('.platform-shell .app-sidebar').getByRole('button', { name: 'Businesses', exact: true }).click()
      await t.page.getByRole('heading', { name: 'No businesses created yet' }).waitFor()
      console.log('PASS SA-03 combined filters, UTC creation date and clear at ' + width + 'px')
      await t.page.route('**/api/platform/customers?*', route => {
        const params = new URL(route.request().url()).searchParams
        const items = [
          { id: 20, email: 'owner@example.test', emailConfirmed: true, ownedBusinessCount: 1 },
          { id: 21, email: 'pending@example.test', emailConfirmed: false, ownedBusinessCount: 0 }
        ].filter(item => !params.has('emailConfirmed') ||
          params.get('emailConfirmed') === String(item.emailConfirmed))
        return response(route, 200, { items, total: items.length, page: 1, pageSize: 20 })
      })
      await t.page.route('**/api/platform/customers/20', route => response(route, 200, {
        id: 20, email: 'owner@example.test', emailConfirmed: true, canResetPassword: true,
        businesses: [{ id: 42, name: 'Matching Retail', typeName: 'Retail', planCode: 'STARTER',
          subscriptionStatus: 'Active', accessStatus: 'Inactive' }]
      }))
      if (width === 360) await t.page.getByRole('button', { name: 'Open navigation' }).click()
      await t.page.locator('.platform-shell .app-sidebar').getByRole('button', { name: 'Customers', exact: true }).click()
      const verification = t.page.getByLabel('Filter by account approval')
      await verification.selectOption('false')
      await t.page.getByRole('button', { name: 'View customer pending@example.test' }).waitFor()
      await t.page.getByRole('button', { name: 'View customer owner@example.test' }).waitFor({ state: 'hidden' })
      await verification.selectOption('true')
      await t.page.getByRole('button', { name: 'View customer owner@example.test' }).click()
      await t.page.getByRole('heading', { name: 'Customer Details' }).waitFor()
      assert.equal(await t.page.locator('.platform-customer-summary').count(), 0)
      let resetCalls = 0
      await t.page.route('**/api/platform/owner-accounts/20/reset-password', route => {
        assert.equal(route.request().method(), 'POST')
        assert.deepEqual(route.request().postDataJSON(), { password: 'NewOwnerPassword123!', reason: 'Approved owner password reset' })
        resetCalls++
        return response(route, 204)
      })
      await t.page.getByRole('button', { name: 'Reset password', exact: true }).click()
      await t.page.locator('#reset-owner-password').fill('NewOwnerPassword123!')
      await t.page.locator('#reset-owner-confirm').fill('DifferentPassword123!')
      await t.page.locator('#reset-owner-reason').fill('Approved owner password reset')
      assert.equal(await t.page.getByRole('button', { name: 'Confirm reset' }).isDisabled(), true)
      await t.page.locator('#reset-owner-confirm').fill('NewOwnerPassword123!')
      await t.page.getByRole('button', { name: 'Confirm reset' }).click()
      await t.page.getByText('Owner password reset. Previous sessions signed out.', { exact: true }).waitFor()
      assert.equal(resetCalls, 1)
      assert.equal(await t.page.locator('#reset-owner-password').count(), 0)
      console.log('PASS Super Admin Owner password reset UI at ' + width + 'px (mocked API)')
      const ownedBusiness = t.page.getByRole('row').filter({ hasText: 'Matching Retail' })
      await ownedBusiness.getByRole('cell', { name: 'Inactive', exact: true }).waitFor()
      assert.equal(await ownedBusiness.getByRole('cell', { name: 'Active', exact: true }).count(), 0)
      await ownedBusiness.getByRole('button', { name: 'View Business' }).click()
      await t.page.getByRole('heading', { name: 'Matching Retail', exact: true }).waitFor()
      await t.page.getByRole('button', { name: 'All businesses' }).click()
      console.log('PASS SA-14/SA-15 customer filter and owned business navigation at ' + width + 'px')
    }
    await t.page.getByRole('button', { name: 'Create Business', exact: true }).click()
    await t.page.getByRole('alert').filter({ hasText: block.message }).waitFor()
    assert.equal(await t.page.getByLabel('Business Type').count(), 0)
    await t.screenshot('SA-07-eligibility-blocked-' + width)

    eligible = true
    await t.page.getByRole('button', { name: 'Retry', exact: true }).click()
    await t.page.getByLabel('Business Name').fill('QA Retail Shop')
    const provisionLayout = () => t.page.locator('.provision-form').evaluate(form => {
      const bounds = form.getBoundingClientRect()
      return { width: bounds.width, height: bounds.height, scrollHeight: document.documentElement.scrollHeight }
    })
    const beforeLookup = await provisionLayout()
    await t.page.locator('#provision-type').click()
    const typeDialog = t.page.getByRole('dialog', { name: 'Select business type' })
    await typeDialog.waitFor()
    assert.deepEqual(await provisionLayout(), beforeLookup, 'Business type lookup must not resize the creation form')
    await t.page.locator('#provision-type-search-option-1').click()
    await typeDialog.waitFor({ state: 'hidden' })
    await t.page.getByLabel('Business Subtype (optional)', { exact: true }).selectOption('1')
    await t.page.getByLabel('Country').selectOption('IN')
    assert.equal(await t.page.getByLabel('Currency').inputValue(), 'INR')
    assert.equal(await t.page.getByLabel('Timezone').inputValue(), 'Asia/Kolkata')
    await t.page.getByRole('button', { name: 'Next: Owner' }).click()
    await t.page.getByRole('heading', { name: 'Owner & Access' }).waitFor()
    if (width === 1366) {
      const ownerEmail = 'owner@example.test'
      const submissions = []
      let accountCreated = false
      await t.page.route('**/api/platform/owner-lookup?*', route => {
        const email = new URL(route.request().url()).searchParams.get('email')
        if (email === 'staff@example.test')
          return response(route, 409, { code: 'OWNER_ACCOUNT_UNAVAILABLE', message: 'This existing account cannot be assigned as Owner.' })
        if (email === 'wrong-response@example.test')
          return response(route, 200, { id: 20, email: 'different-owner@example.test', verified: true })
        if (email === 'new-owner@example.test' && !accountCreated)
          return response(route, 404, { message: 'Owner account not found.' })
        return response(route, 200, { id: 20, email: email ?? ownerEmail, verified: true })
      })
      let creationCalls = 0
      await t.page.route('**/api/platform/owner-accounts', route => {
        const sent = route.request().postDataJSON()
        assert.equal(sent.email, 'new-owner@example.test')
        assert.equal(sent.password, 'OwnerPassword123!')
        assert.equal(sent.reason, 'Approved new store owner account')
        assert.equal(sent.confirmed, true)
        creationCalls++
        accountCreated = true
        return response(route, 201, { id: 21, email: sent.email, verified: true })
      })
      await t.page.getByLabel('Owner Email Address').fill('staff@example.test')
      await t.page.getByRole('button', { name: 'Verify Owner' }).click()
      await t.page.getByRole('alert').filter({ hasText: 'cannot be assigned as Owner' }).waitFor()
      assert.equal(await t.page.getByRole('button', { name: 'Create Owner account' }).count(), 0)
      await t.page.getByLabel('Owner Email Address').fill('wrong-response@example.test')
      await t.page.getByRole('button', { name: 'Verify Owner' }).click()
      await t.page.getByRole('alert').filter({ hasText: 'Owner verification did not match' }).waitFor()
      await t.page.getByRole('heading', { name: 'Owner & Access' }).waitFor()
      await t.page.getByLabel('Owner Email Address').fill('new-owner@example.test')
      await t.page.getByRole('button', { name: 'Verify Owner' }).click()
      await t.page.getByRole('heading', { name: 'Create Owner account' }).waitFor()
      await t.page.getByLabel('Password (at least 12 characters)', { exact: true }).fill('OwnerPassword123!')
      await t.page.getByLabel('Confirm password', { exact: true }).fill('WrongPassword123!')
      await t.page.getByLabel('Reason (audit log)').fill('Approved new store owner account')
      await t.page.getByRole('checkbox', { name: /confirm this account belongs/ }).check()
      assert.equal(await t.page.getByRole('button', { name: 'Create Owner account' }).isDisabled(), true)
      await t.page.getByLabel('Confirm password', { exact: true }).fill('OwnerPassword123!')
      await t.page.getByRole('button', { name: 'Create Owner account' }).click()
      await t.page.getByText('14 days from business creation').waitFor()
      assert.equal(creationCalls, 1)
      await t.page.getByRole('button', { name: 'Back', exact: true }).click()
      await t.page.getByLabel('Owner Email Address').fill(ownerEmail)
      await t.page.route('**/api/platform/businesses', route => {
        if (route.request().method() !== 'POST') return route.fallback()
        submissions.push(route.request().postDataJSON())
        if (submissions.length === 1) {
          trialDays = 21
          return response(route, 409, {
            code: 'TRIAL_DURATION_CHANGED',
            message: 'The trial duration changed. Review and confirm the updated duration.'
          })
        }
        if (submissions.length === 2) return route.abort('connectionreset')
        return response(route, 200, {
          id: 42, alreadyExists: true, trialEndsAtUtc: '2026-12-07T15:00:00Z'
        })
      })
      await t.page.getByLabel('Owner Email Address').fill(ownerEmail)
      await t.page.getByRole('button', { name: 'Verify Owner' }).click()
      await t.page.getByText('14 days from business creation').waitFor()
      await t.page.getByRole('button', { name: 'Review Business' }).click()
      await t.page.getByText('Starter · 14-day trial').waitFor()
      await t.page.getByRole('checkbox', { name: /checked the business details/ }).check()
      await t.page.getByRole('button', { name: 'Back', exact: true }).click()
      await t.page.getByRole('button', { name: 'Review Business' }).click()
      assert.equal(await t.page.getByRole('checkbox', { name: /checked the business details/ }).isChecked(), false)
      assert.equal(await t.page.getByRole('button', { name: 'Confirm & Create Business' }).isDisabled(), true)
      await t.page.getByRole('checkbox', { name: /checked the business details/ }).check()
      await t.page.getByRole('button', { name: 'Confirm & Create Business' }).click()
      await t.page.getByRole('alert').filter({ hasText: 'The trial duration changed' }).waitFor()
      await t.page.getByText('Starter · 21-day trial').waitFor()
      const confirmation = t.page.getByRole('checkbox', { name: /checked the business details/ })
      assert.equal(await confirmation.isChecked(), false)
      assert.equal(await t.page.getByRole('button', { name: 'Confirm & Create Business' }).isDisabled(), true)
      await confirmation.check()
      await t.page.getByRole('button', { name: 'Confirm & Create Business' }).click()
      await t.page.getByRole('alert').filter({ hasText: 'previous request may have completed' }).waitFor()
      assert.equal(await t.page.getByRole('button', { name: 'Back', exact: true }).isDisabled(), true)
      assert.equal(await t.page.locator('.provision-heading .back-link').isDisabled(), true)
      const pending = await t.page.evaluate(() => JSON.parse(sessionStorage.getItem('business-saas.platform-provision.v1.10')))
      assert.deepEqual(pending,submissions[1],'Persist the exact submitted request before retry')
      assert.equal(Object.hasOwn(pending,'password'),false)
      await t.page.reload()
      await t.page.getByRole('button', { name: 'Create Business', exact: true }).click()
      await t.page.getByRole('heading', { name: 'Recover business creation' }).waitFor()
      await t.page.getByRole('button', { name: 'Retry Creation' }).click()
      await t.page.getByRole('heading', { name: 'Business creation confirmed' }).waitFor()
      assert.equal(await t.page.evaluate(() => sessionStorage.getItem('business-saas.platform-provision.v1.10')),null)
      await t.page.getByText('QA Retail Shop · Business ID 42').waitFor()
      await t.page.getByText(ownerEmail + ' was assigned as Owner.').waitFor()
      await t.page.getByText(/Trial ends .*(8|20):30.*Asia\/Kolkata/).waitFor()
      assert.equal(await t.page.locator('time').getAttribute('datetime'), '2026-12-07T15:00:00Z')
      assert.equal(submissions.length, 3)
      assert.equal(submissions[0].businessSubtypeId, 1)
      assert.equal(submissions[1].businessSubtypeId, 1)
      assert.equal(submissions[0].expectedTrialDays, 14)
      assert.equal(submissions[1].expectedTrialDays, 21)
      assert.ok(submissions[1].requestKey)
      assert.deepEqual(submissions[2], submissions[1])
      await t.screenshot('SA-08-provisioning-recovered')
      console.log('PASS SA-08 lost creation response recovers with the same request key')
    }
    await t.check()
    await t.context.close()
    console.log('PASS SA-07 provisioning eligibility block and recovery at ' + width + 'px')
  }

  // Built-in locale smoke test: no login or API data is required to switch languages.
  {
    const context = await browser.newContext({ viewport: { width: 360, height: 780 } })
    try {
      const page = await context.newPage()
      await page.route('**/api/**', route => {
        const path = new URL(route.request().url()).pathname
        return path.endsWith('/auth/options') ? response(route, 200, { canRegister: false }) : response(route, 401, {})
      })
      await page.goto(base)
      await page.getByRole('heading', { name: 'Sign in', exact: true }).waitFor()
      await page.getByRole('combobox', { name: 'Language' }).selectOption('hi')
      await page.getByRole('heading', { name: 'साइन इन', exact: true }).waitFor()
      assert.equal(await page.locator('html').getAttribute('lang'), 'hi')
      assert.equal(await page.locator('html').getAttribute('dir'), 'ltr')
      await page.reload()
      await page.getByRole('heading', { name: 'साइन इन', exact: true }).waitFor()
      await page.getByRole('combobox', { name: 'भाषा' }).selectOption('ar')
      await page.getByRole('heading', { name: 'تسجيل الدخول', exact: true }).waitFor()
      assert.equal(await page.locator('html').getAttribute('dir'), 'rtl')
      await page.screenshot({ path: resolve(output, 'auth-language-ar-360.png'), fullPage: true })
      await page.getByRole('combobox', { name: 'اللغة' }).selectOption('en')
      await page.getByRole('heading', { name: 'Sign in', exact: true }).waitFor()
      assert.equal(await page.locator('html').getAttribute('dir'), 'ltr')
    } finally { await context.close() }
    console.log('PASS built-in login locale switching, persistence and document direction')
  }

  console.log('PASS all first-screen browser QA scenarios')
} finally {
  await browser.close()
}
