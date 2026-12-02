import { useState } from 'react'
import type { DashboardReportScope } from './ownerDashboardData'
import { LanguageSelect, useLocalization } from './Localization'
import {
  CreditCard, FileText, ReceiptText, RotateCcw, Store, Tags, Users
} from 'lucide-react'
import type { RetailDashboard } from './api'
import BusinessPostedSales from './BusinessPostedSales'
import BusinessReturns from './BusinessReturns'
import BusinessDailySales from './BusinessDailySales'
import BusinessOutstanding from './BusinessOutstanding'
import BusinessRegisterClosing from './BusinessRegisterClosing'
import BusinessBillingSettings from './BusinessBillingSettings'
import BusinessReceiptSettings from './BusinessReceiptSettings'
import SubscriptionCheckout from './SubscriptionCheckout'
import TeamMembers from './TeamMembers'
import RetailMasters from './RetailMasters'

export type BusinessPreviewModule = 'sales' | 'reports' | 'settings'
export type SettingsTab = 'general' | 'print' | 'billing' | 'subscription' | 'staff' | 'masters'
const settingsTabs: SettingsTab[] = ['general', 'print', 'billing', 'subscription', 'staff', 'masters']
const settingsLabels = ['settings.general', 'settings.print', 'settings.billing', 'settings.subscription', 'nav.staff', 'nav.masters'] as const

const modules = {
  sales: {
    title: 'Sales & Returns',
    tabs: [
      { name: 'Invoices', Icon: ReceiptText, title: 'Posted Sales', description: 'Posted sales receipts and invoices.' },
      { name: 'Returns', Icon: RotateCcw, title: 'Returns & Refunds', description: 'Original sale quantities and eligible refunds.' }
    ]
  },
  reports: {
    title: 'Reports',
    tabs: [
      { name: 'Sales', Icon: ReceiptText, title: 'Daily Sales Report', description: 'Sales, returns and reconciled payments.' },
      { name: 'Outstanding', Icon: CreditCard, title: 'Customer Outstanding', description: 'Unpaid credit invoices and overdue aging by business date.' },
      { name: 'Day Closing', Icon: ReceiptText, title: 'Cash Register Closing', description: 'Review and close individual cash shifts.' }
    ]
  },
  settings: {
    title: 'Business Settings',
    tabs: [
      { name: 'General', Icon: Store, title: 'Business Identity', description: 'Registered business and market information.' },
      { name: 'Invoice & Print', Icon: FileText, title: 'Invoice & Print', description: '80mm/A4 templates and visible receipt fields.' },
      { name: 'Billing & Payments', Icon: CreditCard, title: 'Billing & Payments', description: 'Choose which released payment methods are available for your store.' },
      { name: 'Subscription & billing', Icon: CreditCard, title: 'Subscription & billing', description: 'Manage your business subscription.' },
      { name: 'Staff & Access', Icon: Users, title: 'Staff & Access', description: 'Manage staff accounts and branch permissions.' },
      { name: 'Product Masters', Icon: Tags, title: 'Product Masters', description: 'Manage product groups, categories, brands and units.' }
    ]
  }
} as const

export default function BusinessPreview({ module, dashboard, userId, onBillingUpdated, settingsTab, onSettingsTabChange, initialReportTab = 0, dashboardReportScope }: {
  module: BusinessPreviewModule
  dashboard: RetailDashboard
  userId: number
  onBillingUpdated?: () => void
  settingsTab: SettingsTab
  onSettingsTabChange: (tab: SettingsTab) => void
  initialReportTab?: number
  dashboardReportScope?: DashboardReportScope
}) {
  const { t } = useLocalization()
  const item = modules[module]
  const [reportTab, setReportTab] = useState(module === 'reports' && initialReportTab === 1 ? 1 : 0)
  const tab = module === 'settings' ? settingsTabs.indexOf(settingsTab) : reportTab
  const selectTab = (index: number) => module === 'settings'
    ? onSettingsTabChange(settingsTabs[index]) : setReportTab(index)
  const selected = item.tabs[tab]
  const generalSettings = module === 'settings' && tab === 0
  const subscriptionSettings = module === 'settings' && tab === 3 && dashboard.roleCode === 'Owner'
  const billingSettings = module === 'settings' && tab === 2 && dashboard.roleCode === 'Owner'
  const receiptSettings = module === 'settings' && tab === 1 && dashboard.roleCode === 'Owner'
  const postedSales = module === 'sales' && tab === 0 && dashboard.roleCode === 'Owner'
  const postedReturns = module === 'sales' && tab === 1 && dashboard.roleCode === 'Owner'
  const dailySales = module === 'reports' && tab === 0 && dashboard.roleCode === 'Owner'
  const outstanding = module === 'reports' && tab === 1 && dashboard.roleCode === 'Owner'

  return <div className={'business-preview' + (module === 'settings' ? ' owner-settings' : '')}>
    <div className="business-preview-heading">
      <h2>{module === 'settings' ? t('nav.settings') : item.title}</h2>
    </div>

    <div className="business-preview-tabs" role="tablist" aria-label={`${item.title} sections`}>
      {item.tabs.map((entry, index) => {
        const TabIcon = entry.Icon
        return <button type="button" role="tab" aria-selected={index === tab}
          className={index === tab ? 'is-active' : ''} key={entry.name}
          onClick={() => selectTab(index)}>
          <TabIcon size={17} aria-hidden="true" /> <span>{module === 'settings' ? t(settingsLabels[index]) : entry.name}</span>
        </button>
      })}
    </div>

    {module === 'settings' && tab === 4 ? <div role="tabpanel">
      <TeamMembers businessId={dashboard.business.id} canOperate={dashboard.canOperate}
        cashSaleEnabled={!!dashboard.cashSaleEnabled} locations={dashboard.locations} />
    </div> : module === 'settings' && tab === 5 ? <div role="tabpanel">
      <RetailMasters businessId={dashboard.business.id} canOperate={dashboard.canOperate} />
    </div> : <section className="content-section business-preview-content" role="tabpanel">
      {!subscriptionSettings && <h3>{selected.title}</h3>}
      {!subscriptionSettings && !postedSales && !postedReturns && <p className="business-preview-description">{dailySales ? 'Daily sales, returns and cash receipts by payment scope.' : selected.description}</p>}
      {subscriptionSettings ? <SubscriptionCheckout key={dashboard.business.id} businessId={dashboard.business.id} /> :
        postedSales ? <BusinessPostedSales dashboard={dashboard} userId={userId} initialScope={dashboardReportScope} /> :
        postedReturns ? <BusinessReturns dashboard={dashboard} /> :
        dailySales ? <BusinessDailySales dashboard={dashboard} initialScope={dashboardReportScope} /> :
        module === 'reports' && tab === 2 && dashboard.roleCode === 'Owner' ? <BusinessRegisterClosing key={dashboard.business.id + ':' + userId} dashboard={dashboard} userId={userId} /> :
        outstanding ? <BusinessOutstanding businessId={dashboard.business.id} /> : receiptSettings ?
          <BusinessReceiptSettings businessId={dashboard.business.id} canOperate={dashboard.canOperate}
            onSaved={() => onBillingUpdated?.()} /> :
          billingSettings ? <BusinessBillingSettings
        businessId={dashboard.business.id} canOperate={dashboard.canOperate}
        onSaved={() => onBillingUpdated?.()} /> : generalSettings ? <dl className="business-preview-identity">
        <div><dt>Business name</dt><dd>{dashboard.business.name}</dd></div>
        <div><dt>Business type</dt><dd>{dashboard.business.typeName}</dd></div>
        <div><dt>Country</dt><dd>{dashboard.business.countryCode}</dd></div>
        <div><dt>Currency</dt><dd>{dashboard.business.currencyCode}</dd></div>
        <div><dt>Timezone</dt><dd>{dashboard.business.timeZoneId}</dd></div>
        <div><dt>Authorized locations</dt><dd>{dashboard.locations.length.toLocaleString()}</dd></div>
      </dl> : null}
      {generalSettings && <div className="mt-3"><p>{t('settings.languageHint')}</p><LanguageSelect /></div>}
    </section>}
  </div>
}
