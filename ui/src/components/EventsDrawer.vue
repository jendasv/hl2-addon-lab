<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import { NButton, NDrawer, NDrawerContent, NEmpty } from 'naive-ui'
import { useHostStore } from '../stores/host'

const show = defineModel<boolean>('show', { required: true })
const { t } = useI18n()
const host = useHostStore()
</script>

<template>
  <n-drawer
    v-model:show="show"
    :width="560"
    placement="right"
  >
    <n-drawer-content
      :title="t('events.title')"
      closable
    >
      <template #footer>
        <n-button
          size="small"
          :disabled="!host.events.length"
          @click="host.clearEvents()"
        >
          {{ t('events.clear') }}
        </n-button>
      </template>
      <n-empty
        v-if="!host.events.length"
        :description="t('events.empty')"
      />
      <div
        v-for="(e, i) in [...host.events].reverse()"
        :key="i"
        class="event"
        :class="{ bad: e.level === 'error' || (!e.level && /Failed|Error|Locked/.test(e.code)), warn: e.level === 'warning', good: e.level === 'success' }"
      >
        <span class="time">{{ e.time }}</span>
        <span>{{ e.text }}</span>
      </div>
    </n-drawer-content>
  </n-drawer>
</template>

<style scoped>
.event { display: flex; gap: 8px; font-family: Consolas, monospace; font-size: 12px; padding: 2px 0; overflow-wrap: anywhere; }
.event.bad { color: #d03050; }
.event.warn { color: #f0a020; }
.event.good { color: #18a058; }
.time { opacity: 0.6; flex: none; }
</style>
