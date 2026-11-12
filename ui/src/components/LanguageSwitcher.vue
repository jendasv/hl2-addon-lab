<script setup lang="ts">
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'
import { NSelect } from 'naive-ui'
import { SUPPORTED_LOCALES } from '../i18n'
import { useSettingsStore } from '../stores/settings'

const { t } = useI18n()
const settings = useSettingsStore()

// Each language is listed under its own name (language.name in its locale file).
const options = computed(() =>
  SUPPORTED_LOCALES.map((code) => ({ value: code, label: t('language.name', {}, { locale: code }) })),
)
</script>

<template>
  <n-select
    data-test="language-switcher"
    :aria-label="t('language.label')"
    :value="settings.language"
    :options="options"
    size="small"
    style="width: 140px"
    @update:value="settings.setLanguage"
  />
</template>
