<script setup lang="ts">
import { ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { NButton, NSpace, NText } from 'naive-ui'
import { RpcError, call } from '../host/rpc'
import { useTasksStore } from '../stores/tasks'
import { useFlashStore } from '../stores/flash'

/** Mirrors `AddonLab.Host.Ui.PromptProposal`. */
interface PromptProposal {
  block: string | null
  note: string | null
  /** Time stamp of the apply, `yes` when the prompt already equals the proposal, null = not applied. */
  applied: string | null
}

const { t } = useI18n()
const tasks = useTasksStore()
const proposal = ref<PromptProposal | null>(null)
const refining = ref(false)
const applying = ref(false)
/** Results of actions go to the global flash message (and the event log). */
const flash = useFlashStore()

function params(): Record<string, unknown> | null {
  const s = tasks.selected
  return s ? { folder: s.folder, material: s.material } : null
}

function errorText(e: unknown): string {
  return e instanceof RpcError ? `${t(`rpc.error.${e.code}`)} ${e.message}`.trim() : String(e)
}

async function loadProposal(reset = true): Promise<void> {
  const p = params()
  if (reset) {
    proposal.value = null
  }
  if (!p) return
  try {
    proposal.value = await call<PromptProposal | null>('prompt.proposal', p)
  } catch {
    proposal.value = null
  }
}

async function refine(): Promise<void> {
  const p = params()
  if (!p) return
  refining.value = true
  try {
    proposal.value = await call<PromptProposal | null>('prompt.refine', p)
  } catch (e) {
    flash.error(errorText(e))
  } finally {
    refining.value = false
  }
}

async function apply(): Promise<void> {
  const p = params()
  if (!p) return
  applying.value = true
  try {
    const r = await call<{ outcome: string }>('prompt.apply', p)
    flash.status(r.outcome, t(`refine.outcome.${r.outcome}`))
    await Promise.all([tasks.loadDetail(), loadProposal(false)])
  } catch (e) {
    flash.error(errorText(e))
  } finally {
    applying.value = false
  }
}

watch(() => `${tasks.selected?.folder}|${tasks.selected?.material}`, () => loadProposal(), { immediate: true })
</script>

<template>
  <n-space
    vertical
    :size="8"
    style="margin-top: 8px"
    data-test="prompt-refine"
  >
    <n-space
      align="center"
      :size="8"
    >
      <n-button
        size="small"
        :loading="refining"
        data-test="refine"
        @click="refine"
      >
        {{ t('refine.button') }}
      </n-button>
      <n-text
        v-if="refining"
        depth="3"
      >
        {{ t('refine.running') }}
      </n-text>
    </n-space>
    <!-- an applied proposal is already the prompt above – shown again only after a new Refine with Claude -->
    <template v-if="proposal?.block && !proposal.applied">
      <n-text strong>
        {{ t('refine.proposal') }}
      </n-text>
      <pre class="proposal">{{ proposal.block }}</pre>
      <n-text
        v-if="proposal.note"
        depth="3"
      >
        {{ t('refine.note', { note: proposal.note }) }}
      </n-text>
      <n-button
        size="small"
        type="primary"
        :loading="applying"
        data-test="apply-proposal"
        @click="apply"
      >
        {{ t('refine.apply') }}
      </n-button>
    </template>
  </n-space>
</template>

<style scoped>
.proposal {
  white-space: pre-wrap; overflow-wrap: anywhere; margin: 0; font-family: Consolas, monospace; font-size: 12px;
  max-height: 320px; overflow: auto; padding: 6px; border: 1px dashed var(--al-accent); border-radius: 4px;
}
</style>
