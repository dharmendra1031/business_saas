import { createContext, useContext, useEffect, useState, type ReactNode } from 'react'
import en from './locales/en.json'
import hi from './locales/hi.json'
import ar from './locales/ar.json'

const packs = { en, hi, ar } satisfies Record<string, Record<keyof typeof en, string>>
type Locale = keyof typeof packs
type TranslationKey = keyof typeof en
const storageKey = 'business-saas.locale'
const languages = [
  { code: 'en', name: 'English', direction: 'ltr' },
  { code: 'hi', name: 'हिन्दी', direction: 'ltr' },
  { code: 'ar', name: 'العربية', direction: 'rtl' }
] as const

function isLocale(value: string | null): value is Locale {
  return languages.some(language => language.code === value)
}

function initialLocale(): Locale {
  try {
    const stored = localStorage.getItem(storageKey)
    return isLocale(stored) ? stored : 'en'
  } catch { return 'en' }
}

const Localization = createContext<{
  locale: Locale
  setLocale: (value: Locale) => void
  t: (key: TranslationKey) => string
}>({ locale: 'en', setLocale: () => {}, t: key => en[key] })

export function LocalizationProvider({ children }: { children: ReactNode }) {
  const [locale, setLocale] = useState<Locale>(initialLocale)
  useEffect(() => {
    document.documentElement.lang = locale
    document.documentElement.dir = languages.find(language => language.code === locale)?.direction ?? 'ltr'
    try { localStorage.setItem(storageKey, locale) } catch { /* Storage may be unavailable. */ }
  }, [locale])
  return <Localization.Provider value={{ locale, setLocale, t: key => packs[locale][key] || en[key] }}>
    {children}
  </Localization.Provider>
}

export function useLocalization() { return useContext(Localization) }

export function LanguageSelect() {
  const { locale, setLocale, t } = useLocalization()
  return <select className="form-select form-select-sm" style={{ width: 'auto', maxWidth: '100%', minHeight: 32 }}
    aria-label={t('common.language')} value={locale} onChange={event => {
      if (isLocale(event.target.value)) setLocale(event.target.value)
    }}>
    {languages.map(language => <option key={language.code} value={language.code} lang={language.code} dir={language.direction}>
      {language.name}
    </option>)}
  </select>
}
