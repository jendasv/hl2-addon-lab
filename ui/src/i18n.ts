import { createI18n } from 'vue-i18n'
import { csCZ, dateCsCZ, dateEnUS, enUS, type NDateLocale, type NLocale } from 'naive-ui'

/** Message schema = the default (English) locale; other locales must have the same keys (tested). */
import en from './locales/en.json'

export type MessageSchema = typeof en

/** Locale files are discovered automatically: adding a language = adding `locales/<code>.json`. */
const files = import.meta.glob<MessageSchema>('./locales/*.json', { eager: true, import: 'default' })

export const messages: Record<string, MessageSchema> = Object.fromEntries(
  Object.entries(files).map(([path, msgs]) => [path.replace(/^.*\/(.+)\.json$/, '$1'), msgs]),
)

export const DEFAULT_LOCALE = 'en'

/** Supported locale codes, default first, the rest ordinal-sorted. */
export const SUPPORTED_LOCALES: string[] = [
  DEFAULT_LOCALE,
  ...Object.keys(messages)
    .filter((code) => code !== DEFAULT_LOCALE)
    .sort(),
]

export function isSupportedLocale(code: string): boolean {
  return SUPPORTED_LOCALES.includes(code)
}

/** Naive UI component locales; a language without an entry falls back to English. */
const naiveLocales: Record<string, { locale: NLocale; date: NDateLocale }> = {
  en: { locale: enUS, date: dateEnUS },
  cs: { locale: csCZ, date: dateCsCZ },
}

export function naiveLocaleFor(code: string): { locale: NLocale; date: NDateLocale } {
  return naiveLocales[code] ?? { locale: enUS, date: dateEnUS }
}

export function createAppI18n(locale: string = DEFAULT_LOCALE) {
  return createI18n<[MessageSchema], string, false>({
    legacy: false,
    locale: isSupportedLocale(locale) ? locale : DEFAULT_LOCALE,
    fallbackLocale: DEFAULT_LOCALE,
    messages,
    missingWarn: true,
    fallbackWarn: true,
  })
}
