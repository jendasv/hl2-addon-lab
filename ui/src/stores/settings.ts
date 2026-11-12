import { defineStore } from 'pinia'
import { ref } from 'vue'
import { DEFAULT_LOCALE, isSupportedLocale } from '../i18n'
import { on, send } from '../host/bridge'

/** Message types shared with `AddonLab.Host/Contract`. */
export const MSG_SETTINGS_LANGUAGE = 'settings.language'
export const MSG_SET_LANGUAGE = 'settings.setLanguage'

export const useSettingsStore = defineStore('settings', () => {
  const language = ref(DEFAULT_LOCALE)

  function applyLanguage(code: string): boolean {
    if (!isSupportedLocale(code)) return false
    language.value = code
    return true
  }

  /** User choice: apply locally and persist in the host (app_settings.json). */
  function setLanguage(code: string): void {
    if (applyLanguage(code)) send(MSG_SET_LANGUAGE, { language: code })
  }

  // The host announces the stored language on start and after a change made elsewhere (CLI, another window).
  on(MSG_SETTINGS_LANGUAGE, (payload) => {
    const code = (payload as { language?: unknown } | undefined)?.language
    if (typeof code === 'string') applyLanguage(code)
  })

  return { language, setLanguage }
})
