<script setup lang="ts">
import { computed, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { NButton, NSpace, NSwitch, NTag, NText, NTooltip } from 'naive-ui'
import { RpcError } from '../host/rpc'
import { useHostStore } from '../stores/host'

const emit = defineEmits<{ events: [] }>()

const { t } = useI18n()
const host = useHostStore()
const toggling = ref(false)
const watchError = ref<string | null>(null)

const s = computed(() => host.status)
/** Watcher runs elsewhere (another app / `al watch` / povrch.py) – this window cannot take it over. */
const foreign = computed(() => !!s.value && !s.value.watcherHere && s.value.watcher !== 'None')

async function toggleWatch(on: boolean): Promise<void> {
  toggling.value = true
  watchError.value = null
  try {
    if (on) {
      const block = await host.startWatch()
      if (block) watchError.value = t(`status.watchBlock.${block}`)
    } else {
      await host.stopWatch()
    }
    await host.refreshStatus()
  } catch (e) {
    watchError.value = e instanceof RpcError ? `${t(`rpc.error.${e.code}`)} ${e.message}` : String(e)
  } finally {
    toggling.value = false
  }
}
</script>

<template>
  <n-space
    align="center"
    :size="12"
    data-test="status-bar"
  >
    <template v-if="s">
      <n-tag
        size="small"
        :type="s.gameRunning ? 'warning' : 'default'"
        data-test="status-game"
      >
        {{ s.gameRunning ? t('status.gameRunning') : t('status.gameClosed') }}
      </n-tag>
      <n-tooltip
        v-if="s.lock"
        trigger="hover"
      >
        <template #trigger>
          <n-tag
            size="small"
            :type="s.lock.alive ? 'info' : 'error'"
            data-test="status-lock"
          >
            {{ s.lock.alive ? t('status.deploying', { who: s.lock.holder ?? '?' }) : t('status.staleLock') }}
          </n-tag>
        </template>
        {{ t('status.lockDetail', { who: s.lock.holder ?? '?', since: s.lock.since ?? '?', material: s.lock.material ?? '-' }) }}
      </n-tooltip>
      <n-tag
        v-if="s.busy"
        size="small"
        type="info"
      >
        {{ t('status.busy', { what: s.busy }) }}
      </n-tag>
      <n-space
        align="center"
        :size="6"
      >
        <n-switch
          size="small"
          :value="s.watcherHere"
          :loading="toggling"
          :disabled="foreign"
          data-test="watch-switch"
          @update:value="toggleWatch"
        />
        <n-text>{{ t('status.watcher') }}</n-text>
        <n-text
          v-if="foreign"
          depth="3"
        >
          {{ t(`status.watchBlock.${s.watcher}`) }}
        </n-text>
      </n-space>
      <n-text
        v-if="watchError"
        type="error"
      >
        {{ watchError }}
      </n-text>
    </template>
    <n-button
      size="small"
      data-test="open-events"
      @click="emit('events')"
    >
      {{ t('events.open', { n: host.events.length }) }}
    </n-button>
  </n-space>
</template>
