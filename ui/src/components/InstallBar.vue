<script setup lang="ts">
import { computed, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { NButton, NSpace, NText } from 'naive-ui'
import { RpcError, call } from '../host/rpc'
import { useHostStore } from '../stores/host'
import { useTasksStore, type OperationResult } from '../stores/tasks'
import { useFlashStore } from '../stores/flash'

const { t } = useI18n()
const host = useHostStore()
const tasks = useTasksStore()
const deploying = ref(false)
/** Results of actions go to the global flash message (and the event log). */
const flash = useFlashStore()

const o = computed(() => host.overview)
const blocked = computed(() => deploying.value || !!tasks.running || !!host.status?.busy)

async function deployPending(): Promise<void> {
  deploying.value = true
  try {
    const r = await call<OperationResult>('deploy.pending')
    flash.status(r.status, `${t(`deploy.status.${r.status}`)}: ${r.summary}`)
  } catch (e) {
    flash.error(e instanceof RpcError ? `${t(`rpc.error.${e.code}`)} ${e.message}` : String(e))
  } finally {
    deploying.value = false
    await Promise.all([host.refreshOverview(), tasks.load(), tasks.loadDetail()])
  }
}
</script>

<template>
  <n-space
    v-if="o.ready.length || o.pending.length"
    vertical
    :size="6"
    class="install-bar"
    data-test="install-bar"
  >
    <n-space
      v-if="o.ready.length"
      vertical
      :size="2"
    >
      <n-text strong>
        {{ t('installBar.ready', { n: o.ready.length }) }}
      </n-text>
      <button
        v-for="r in o.ready"
        :key="r.image"
        type="button"
        class="link"
        @click="tasks.select(r.folder, r.material)"
      >
        {{ t('installBar.item', { image: r.image, material: r.material }) }}
      </button>
    </n-space>
    <n-space
      v-if="o.pending.length"
      align="center"
      :size="8"
    >
      <n-text strong>
        {{ t('installBar.pending', { n: o.pending.length, list: o.pending.join(', ') }) }}
      </n-text>
      <n-button
        size="small"
        type="primary"
        :loading="deploying"
        :disabled="blocked"
        data-test="deploy-pending"
        @click="deployPending"
      >
        {{ t('installBar.deployPending') }}
      </n-button>
    </n-space>
  </n-space>
</template>

<style scoped>
.install-bar { padding: 8px; margin-bottom: 8px; border: 1px solid var(--al-accent); border-radius: 6px; }
.link { background: none; border: none; padding: 0; color: var(--al-accent); cursor: pointer; text-align: left; overflow-wrap: anywhere; }
</style>
