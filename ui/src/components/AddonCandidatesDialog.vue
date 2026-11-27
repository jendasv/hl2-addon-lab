<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { NAlert, NButton, NEmpty, NImage, NModal, NPopconfirm, NSpin, NTag, NText } from 'naive-ui'
import { RpcError, call } from '../host/rpc'
import { useHostStore } from '../stores/host'
import { candidateKey, useTasksStore, type AddonCandidate, type OperationResult } from '../stores/tasks'
import type { CompareSource } from './compare'
import CompareDialog, { type CompareMode } from './CompareDialog.vue'
import StepProgress from './StepProgress.vue'
import { useFlashStore } from '../stores/flash'

/**
 * Dialog "Install from addon" (user 26 Nov): workshop addons with the layer's material as tiles – preview, addon,
 * size / match with HL2, Install or Deployed, Compare (the 2048 px comparison with the original and the deployed look).
 */
const open = defineModel<boolean>('show', { required: true })

const { t } = useI18n()
const tasks = useTasksStore()
const host = useHostStore()
const items = ref<AddonCandidate[] | null>(null)
const loading = ref(false)
/** Results of actions go to the global flash message (and the event log). */
const flash = useFlashStore()

/** Thumbnails fit the fixed tile box whole (contain), like the tiles of "Installed surfaces". */
const thumbImg = { style: 'max-width: 210px; max-height: 156px; display: block;' }

const blocked = computed(() => !!tasks.running || !!host.status?.busy || !!host.status?.gameRunning)

function errorText(e: unknown): string {
  return e instanceof RpcError ? `${t(`rpc.error.${e.code}`)} ${e.message}`.trim() : String(e)
}

async function load(): Promise<void> {
  const s = tasks.selected
  if (!s) return
  loading.value = true
  try {
    const r = await call<AddonCandidate[]>('addons.candidates', { folder: s.folder, material: s.material })
    if (tasks.selected === s) items.value = r
  } catch (e) {
    flash.error(errorText(e))
  } finally {
    loading.value = false
  }
}

watch(open, (v) => {
  if (!v) return
  items.value = null
  void load()
})

function isInstalling(c: AddonCandidate): boolean {
  const r = tasks.running
  return !!r && r.folder === tasks.selected?.folder && r.material === tasks.selected?.material && r.image === candidateKey(c.id)
}

async function install(c: AddonCandidate): Promise<void> {
  try {
    const r: OperationResult = await tasks.installAddon(c.id)
    flash.status(r.status, `${t(`install.status.${r.status}`, r.status)}: ${r.summary}`)
  } catch (e) {
    flash.error(errorText(e))
  }
  await load()
}

// comparison: the candidate (2048 px) with the texture deployed now (same size, always offered – which one is better)
// and the HL2 original
const compareOpen = ref(false)
const compareId = ref<string | null>(null)
const compareUrl = ref<string | null>(null)
/** The texture the game shows now, decoded at 2048 px by the host (falls back to the `novy_` preview). */
const currentUrl = ref<string | null>(null)
const mode = ref<CompareMode>('slider')
const left = ref<string | null>(null)
const right = ref<string | null>(null)
const split = ref(50)

/** What the game shows now: the host's 2k decode, else the deployed-look preview while something else than HL2 wins. */
const deployedLook = computed(() => {
  if (currentUrl.value) return currentUrl.value
  const d = tasks.detail
  if (!d?.images.new) return null
  return d.installed && !d.installed.some((s) => s.state === 'deployed') ? null : d.images.new
})

const compareSources = computed<CompareSource[]>(() => {
  const d = tasks.detail
  const list: CompareSource[] = []
  if (compareUrl.value && compareId.value) {
    list.push({ key: 'candidate', url: compareUrl.value, labelKey: 'addons.source.candidate', labelParams: { id: compareId.value } })
  }
  if (d?.images.hl2) list.push({ key: 'hl2', url: d.images.hl2, labelKey: 'addons.source.hl2' })
  if (deployedLook.value) list.push({ key: 'deployed', url: deployedLook.value, labelKey: 'addons.source.deployed' })
  return list
})
const compareOptions = computed(() => compareSources.value.map((s) => ({ value: s.key, label: t(s.labelKey, s.labelParams ?? {}) })))

async function compare(c: AddonCandidate): Promise<void> {
  const s = tasks.selected
  if (!s) return
  try {
    const r = await call<{ url: string; current?: string | null }>('addons.preview2k', { folder: s.folder, material: s.material, id: c.id })
    compareId.value = c.id
    compareUrl.value = r.url
    currentUrl.value = r.current ?? null
    left.value = 'candidate'
    right.value = deployedLook.value && !c.deployed ? 'deployed' : tasks.detail?.images.hl2 ? 'hl2' : null
    split.value = 50
    compareOpen.value = true
  } catch (e) {
    flash.error(errorText(e))
  }
}

function corrText(c: AddonCandidate): string | null {
  return c.corr === null ? null : t('addons.corr', { v: c.corr.toFixed(2) })
}

const verdictTypes: Record<string, 'success' | 'warning' | 'error' | 'default'> = {
  LEPSI: 'success',
  NEPRINOS: 'default',
  ROZMAZANA: 'warning',
  'JINY OBSAH': 'error',
  CHYBA: 'error',
}
</script>

<template>
  <n-modal
    v-model:show="open"
    preset="card"
    :title="t('addons.title', { material: tasks.selected?.material ?? '' })"
    style="width: min(1180px, 96vw)"
    data-test="addons-dialog"
  >
    <n-text
      depth="3"
      style="display: block; margin-bottom: 8px"
    >
      {{ t('addons.hint') }}
    </n-text>
    <n-spin :show="loading">
      <n-text
        v-if="loading && !items"
        depth="3"
        style="display: block; min-height: 60px"
      >
        {{ t('addons.loading') }}
      </n-text>
      <n-empty
        v-else-if="items && !items.length"
        :description="t('addons.none')"
        data-test="addons-none"
      />
      <div
        v-else-if="items"
        class="surfaces"
      >
        <div
          v-for="c in items"
          :key="c.id"
          class="surface"
          :class="{ deployed: c.deployed }"
          data-test="addon-candidate"
        >
          <div class="thumb">
            <n-image
              v-if="c.url"
              :src="c.url"
              :alt="c.id"
              object-fit="contain"
              :img-props="thumbImg"
            />
            <n-text
              v-else
              depth="3"
            >
              {{ t('addons.vmtOnly') }}
            </n-text>
          </div>
          <n-text
            class="name"
            :strong="c.deployed"
            :title="c.folder ? `${c.title ?? c.id} · ${t('addons.folder', { folder: c.folder })}` : (c.title ?? c.id)"
          >
            {{ c.title ? `${c.title} (${c.id})` : c.id }}
          </n-text>
          <div class="tags">
            <n-tag
              v-if="c.w"
              size="small"
              :bordered="false"
              :title="t('addons.sizeHint', { hl2: c.hl2W, cur: c.curW })"
              data-test="candidate-size"
            >
              {{ t('addons.size', { w: c.w, h: c.h }) }}
            </n-tag>
            <n-tag
              v-if="corrText(c)"
              size="small"
              :bordered="false"
              data-test="candidate-corr"
            >
              {{ corrText(c) }}
            </n-tag>
            <n-tag
              v-if="c.verdictLabel"
              size="small"
              :type="verdictTypes[c.verdict ?? ''] ?? 'default'"
              :title="c.fromReserve ? t('addons.reserveHint') : undefined"
              data-test="candidate-verdict"
            >
              {{ c.verdictLabel }}{{ c.fromReserve ? ` · ${t('addons.reserve')}` : '' }}
            </n-tag>
            <n-tag
              v-if="!c.complete"
              size="small"
              type="error"
              :title="t('addons.incompleteHint', { list: c.missing.join(', ') })"
              data-test="candidate-incomplete"
            >
              {{ t('addons.incomplete') }}
            </n-tag>
          </div>
          <div class="actions">
            <n-tag
              v-if="c.deployed"
              type="success"
              data-test="candidate-deployed"
            >
              {{ t('addons.deployed') }}
            </n-tag>
            <n-popconfirm
              v-else
              :positive-text="t('addons.installYes')"
              :negative-text="t('detail.removeNo')"
              @positive-click="install(c)"
            >
              <template #trigger>
                <n-button
                  size="small"
                  type="primary"
                  :disabled="blocked || !c.complete"
                  :loading="isInstalling(c)"
                  :title="!c.complete ? t('addons.incompleteHint', { list: c.missing.join(', ') }) : undefined"
                  data-test="candidate-install"
                >
                  {{ isInstalling(c) ? t('addons.installing') : t('addons.install') }}
                </n-button>
              </template>
              {{ t('addons.installConfirm', { id: c.id }) }}
            </n-popconfirm>
            <n-button
              size="small"
              :disabled="!c.url"
              data-test="candidate-compare"
              @click="compare(c)"
            >
              {{ t('addons.compare') }}
            </n-button>
          </div>
        </div>
      </div>
    </n-spin>
    <step-progress :active="!!tasks.running" />
    <n-alert
      v-if="host.status?.gameRunning"
      type="warning"
      style="margin-top: 8px"
    >
      {{ t('detail.gameRunning') }}
    </n-alert>
    <compare-dialog
      v-model:show="compareOpen"
      v-model:mode="mode"
      v-model:left="left"
      v-model:right="right"
      v-model:split="split"
      :sources="compareSources"
      :options="compareOptions"
      :title="t('addons.compareTitle', { id: compareId ?? '' })"
    />
  </n-modal>
</template>

<style scoped>
/* same tiles as the card "Installed surfaces" (LayerDetail.vue) */
.surfaces { display: grid; grid-template-columns: repeat(auto-fill, 236px); gap: 12px; }
.surface {
  display: flex; flex-direction: column; align-items: center; gap: 6px; box-sizing: border-box;
  padding: 8px; border: 1px solid var(--al-border); border-radius: 6px;
}
.thumb {
  position: relative; width: 218px; height: 164px; display: flex; align-items: center; justify-content: center;
  background: rgba(127, 127, 127, 0.08); border-radius: 4px;
}
.thumb :deep(.n-image) { display: flex; align-items: center; justify-content: center; max-width: 100%; max-height: 100%; }
.name { width: 100%; text-align: center; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
.tags { min-height: 22px; display: flex; align-items: center; justify-content: center; gap: 4px; flex-wrap: wrap; }
.surface.deployed { border-color: var(--al-accent); }
.actions { margin-top: auto; display: flex; gap: 4px; justify-content: center; flex-wrap: wrap; }
</style>
