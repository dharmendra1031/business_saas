// Read-only contracts for existing report endpoints.
export interface DashboardReportScope { date: string; locationId: number }
export interface SalesRow {
  currencyCode: string; receiptCount: number; salesTotal: number; refundTotal: number;
  netSales: number; cashSales: number; creditSales: number; creditCollections: number
}
export interface DailyReport { date: string; timeZoneId: string; totals: SalesRow[] }
export interface AgingRow { currencyCode: string; outstanding: number; overdue: number }
export interface OutstandingReport { businessDate: string; timeZoneId: string; totals: AgingRow[] }
export interface RecentInvoice { id: number; locationId: number; locationName?: string | null;
  currencyCode: string; total: number; postedAtUtc: string; paymentMethod: 'Cash' | 'Credit'; status: string }
export interface InvoiceReport { items: RecentInvoice[] }

export function businessDate(timeZone: string, now = new Date()): string {
  const parts = new Intl.DateTimeFormat('en-CA', { timeZone, year: 'numeric', month: '2-digit', day: '2-digit' }).formatToParts(now)
  return ['year', 'month', 'day'].map(key => parts.find(x => x.type === key)?.value).join('-')
}
export function reportPaths(businessId: number, locationId: number, date: string) {
  const base = '/businesses/' + businessId
  const query = new URLSearchParams({ locationId: String(locationId), date, includeCredit: 'true' })
  const invoices = new URLSearchParams({ locationId: String(locationId), page: '1', fromDate: date, toDate: date, payment: 'All', status: 'All' })
  return { sales: base + '/cash-sales/daily-report?' + query, invoices: base + '/cash-sales/business-receipts?' + invoices,
    outstanding: base + '/customers/outstanding-report?page=1&overdueOnly=false' }
}
export function stockCounts(alerts: {count: number; outOfStockCount: number} | null | undefined) {
  if (!alerts || !Number.isSafeInteger(alerts.count) || !Number.isSafeInteger(alerts.outOfStockCount) ||
      alerts.outOfStockCount < 0 || alerts.count < alerts.outOfStockCount) return null
  return { low: alerts.count - alerts.outOfStockCount, out: alerts.outOfStockCount }
}
export function validMoney(value: unknown): value is number { return typeof value === 'number' && Number.isFinite(value) }
export function validCount(value: unknown): value is number { return Number.isSafeInteger(value) && Number(value) >= 0 }
export function validCurrency(code: unknown): code is string { return typeof code === 'string' && /^[A-Z]{3}$/.test(code) }
export function validateDaily(value: DailyReport, date: string, timeZone: string): DailyReport {
  if (!value || value.date !== date || value.timeZoneId !== timeZone || !Array.isArray(value.totals) ||
      value.totals.some(row => !row || !validCurrency(row.currencyCode) || !validCount(row.receiptCount) ||
        ![row.salesTotal,row.refundTotal,row.netSales,row.cashSales,row.creditSales,row.creditCollections].every(validMoney)) ||
      new Set(value.totals.map(row => row.currencyCode)).size !== value.totals.length) throw new Error('Invalid sales report')
  return value
}
export function validateOutstanding(value: OutstandingReport, timeZone: string): OutstandingReport {
  if (!value || value.timeZoneId !== timeZone || !/^\d{4}-\d{2}-\d{2}$/.test(value.businessDate) || !Array.isArray(value.totals) ||
      value.totals.some(row => !row || !validCurrency(row.currencyCode) || !validMoney(row.outstanding) || !validMoney(row.overdue) ||
        row.outstanding < 0 || row.overdue < 0 || row.overdue > row.outstanding) ||
      new Set(value.totals.map(row => row.currencyCode)).size !== value.totals.length) throw new Error('Invalid outstanding report')
  return value
}
export function validateInvoices(value: InvoiceReport, locationIds: readonly number[], scope: number, date: string, timeZone: string): InvoiceReport {
  if (!value || !Array.isArray(value.items) || value.items.some(row => !row || !validCount(row.id) || row.id === 0 ||
    !locationIds.includes(row.locationId) || (scope !== 0 && row.locationId !== scope) || !validCurrency(row.currencyCode) || !validMoney(row.total) ||
    !['Cash','Credit'].includes(row.paymentMethod) || !['Posted','Partial return','Returned'].includes(row.status) ||
    !Number.isFinite(Date.parse(row.postedAtUtc)) || businessDate(timeZone, new Date(row.postedAtUtc)) !== date)) throw new Error('Invalid invoice report')
  return value
}
