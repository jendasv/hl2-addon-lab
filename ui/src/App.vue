<script setup lang="ts">
import { computed, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { NConfigProvider, NEmpty, NH2, NLayout, NLayoutContent, NLayoutHeader, NSpace, NTag, NText, darkTheme } from 'naive-ui'
import { useOsTheme } from 'naive-ui'
import LanguageSwitcher from './components/LanguageSwitcher.vue'
import { naiveLocaleFor } from './i18n'
import { isHosted } from './host/bridge'
import { useSettingsStore } from './stores/settings'

const { t, locale } = useI18n()
const settings = useSettingsStore()
const osTheme = useOsTheme()

watch(
  () => settings.language,
  (code) => {
    locale.value = code
    document.documentElement.lang = code
    document.title = t('app.title')
  },
  { immediate: true },
)

const naive = computed(() => naiveLocaleFor(settings.language))
const theme = computed(() => (osTheme.value === 'dark' ? darkTheme : null))
const hosted = isHosted()
</script>

<template>
  <n-config-provider
    :theme="theme"
    :locale="naive.locale"
    :date-locale="naive.date"
  >
    <n-layout style="height: 100vh">
      <n-layout-header
        bordered
        style="padding: 10px 16px"
      >
        <n-space
          justify="space-between"
          align="center"
        >
          <n-space
            vertical
            :size="0"
          >
            <n-text
              strong
              data-test="app-title"
            >
              {{ t('app.title') }}
            </n-text>
            <n-text depth="3">
              {{ t('app.subtitle') }}
            </n-text>
          </n-space>
          <n-space align="center">
            <n-tag
              size="small"
              :type="hosted ? 'success' : 'warning'"
            >
              {{ hosted ? t('host.connected') : t('host.browserMode') }}
            </n-tag>
            <language-switcher />
          </n-space>
        </n-space>
      </n-layout-header>
      <n-layout-content content-style="padding: 16px">
        <n-h2>{{ t('tasks.title') }}</n-h2>
        <n-empty
          :description="t('tasks.empty')"
          style="margin-top: 15vh"
        />
      </n-layout-content>
    </n-layout>
  </n-config-provider>
</template>
