<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { NAlert, NButton, NCard, NCode, NCollapse, NCollapseItem, NEmpty, NImage, NPopconfirm, NSpace, NTag, NText } from 'naive-ui'
import { RpcError } from '../host/rpc'
import {
  ImageInputError,
  blobFromDataUrl,
  dataUrlFromTransfer,
  imageFromClipboard,
  imageFromTransfer,
  mayHoldImage,
  pngBase64,
} from '../host/imageInput'
import {
  MSG_IMAGE_EDIT_REGION,
  REGION_RATIO,
  installedKey,
  promptForClipboard,
  useTasksStore,
  type InstalledSurface,
  type OperationResult,
  type SurfaceImage,
} from '../stores/tasks'
import { useHostStore } from '../stores/host'
import { on } from '../host/bridge'
import AddonCandidatesDialog from './AddonCandidatesDialog.vue'
import ComparePanel from './ComparePanel.vue'
import PromptRefine from './PromptRefine.vue'
import PolyHavenDialog from './PolyHavenDialog.vue'
import RegionEditor from './RegionEditor.vue'
import StepProgress from './StepProgress.vue'
import { stateKey, stateTagType } from './stateTag'
import { useFlashStore } from '../stores/flash'

const { t } = useI18n()
const tasks = useTasksStore()
const host = useHostStore()

const d = computed(() => tasks.detail)
const copied = ref<string | null>(null)
/** Results of actions go to the global flash message (and the event log). */
const flash = useFlashStore()
const showPolyHaven = ref(false)
/** Dialog "Install from addon" (workshop addons with this material; replaces the old reserve text, user 26 Nov). */
const showAddons = ref(false)

/** Region editor (2:1 layers): only for pasted sources `<stem>_zdroj_NN.png`. */
const sources = computed(() => d.value?.sources ?? [])
const regionImage = ref<SurfaceImage | null>(null)
const showRegion = ref(false)

function openRegion(name: string): boolean {
  const s = sources.value.find((x) => x.name.toLowerCase() === name.toLowerCase())
  if (!s) return false
  regionImage.value = s
  showRegion.value = true
  return true
}

/** Thumbnails fit the fixed tile box whole (contain), centred – a 1:1 source and 2:1 crops look aligned. */
const thumbImg = { style: 'max-width: 210px; max-height: 156px; display: block;' }

const promptText = computed(() => (d.value?.prompt ? promptForClipboard(d.value.prompt, d.value.generatorNote) : ''))

const previews = computed(() => {
  const imgs = d.value?.images ?? {}
  const ph = d.value?.polyHaven
  // the deployed look right after the original, so the two are side by side
  return (['hl2', 'new', 'game', 'screen'] as const)
    .filter((k) => imgs[k])
    .map((k) => ({
      key: k,
      url: imgs[k]!,
      label: k === 'new' && ph ? t('detail.image.newPolyHaven', { asset: ph }) : t(`detail.image.${k}`),
    }))
})

const blocked = computed(() => !!tasks.running || !!host.status?.busy)

/**
 * Tiles of the card "Installed surfaces" (user 26 Nov): images, Poly Haven and addons with their state. An older host
 * without `installed` gets the images only (deployed = the task image in a deployed state).
 */
const tiles = computed<InstalledSurface[]>(() => {
  const v = d.value
  if (!v) return []
  if (v.installed) return v.installed
  return v.surfaces.map((s) => ({
    kind: 'image' as const,
    name: s.name,
    url: s.url,
    state: s.name === v.summary.image && v.summary.state.kind === 'Deployed' ? ('deployed' as const) : ('notDeployed' as const),
    date: null,
    ready: s.ready,
  }))
})

/** Nothing of the layer wins in the game: the HL2 original is what it shows. */
const hl2Original = computed(() => !!d.value?.installed?.length && !d.value.installed.some((s) => s.state === 'deployed'))

const stateTypes = { deployed: 'success', archive: 'default', notDeployed: 'warning' } as const

/** The task's own state (processed / error …) of its image wins over the tile state while it says more. */
function showsTaskState(s: InstalledSurface): boolean {
  return !!d.value && s.kind === 'image' && s.name === d.value.summary.image && s.state !== 'deployed' && d.value.summary.state.kind !== 'Deployed'
}

/** A Poly Haven / addon tile being installed again from this window. */
function isReinstalling(s: InstalledSurface): boolean {
  const r = tasks.running
  return s.kind !== 'image' && !!r && !!d.value && r.folder === d.value.folder && r.material === d.value.summary.material && r.image === installedKey(s)
}

/** The image is the task's processed source waiting for a deploy: Install only deploys (no second processing). */
function isProcessed(image: string): boolean {
  return !!d.value && d.value.summary.image === image && d.value.summary.state.kind === 'SourceReady'
}

/** Whether this button of this image is the one running (only that one spins). */
function isRunning(image: string, processOnly: boolean): boolean {
  const r = tasks.running
  return !!r && !!d.value && r.folder === d.value.folder && r.material === d.value.summary.material && r.image === image && r.processOnly === processOnly
}

async function copy(key: string, text: string): Promise<void> {
  try {
    await navigator.clipboard.writeText(text)
    copied.value = key
    setTimeout(() => {
      if (copied.value === key) copied.value = null
    }, 1500)
  } catch {
    copied.value = null
  }
}

function errorText(e: unknown): string {
  if (e instanceof RpcError) return `${t(`rpc.error.${e.code}`)} ${e.message}`.trim()
  if (e instanceof ImageInputError) return t(`paste.error.${e.code}`)
  return String(e)
}

const saving = ref(false)
const dragging = ref(false)

async function saveBlob(blob: Blob | null): Promise<void> {
  if (!d.value) return
  saving.value = true
  try {
    if (!blob) throw new ImageInputError('noImage')
    const r = await tasks.saveImage(await pngBase64(blob))
    const args = { path: r.path, w: r.width, h: r.height }
    flash.success(r.source ? t('paste.savedSource', args) : t('paste.saved', args))
    if (r.source) openRegion(r.name)
  } catch (e) {
    flash.error(errorText(e))
  } finally {
    saving.value = false
  }
}

async function pasteButton(): Promise<void> {
  try {
    await saveBlob(await imageFromClipboard())
  } catch (e) {
    flash.error(errorText(e))
  }
}

function onPaste(e: ClipboardEvent): void {
  const target = e.target as HTMLElement | null
  if (!d.value || target?.closest('input, textarea, [contenteditable="true"]')) return
  e.preventDefault()
  void saveBlob(imageFromTransfer(e.clipboardData))
}

function onDragOver(e: DragEvent): void {
  if (!d.value || !mayHoldImage(e.dataTransfer)) return
  e.preventDefault()
  dragging.value = true
}

async function onDrop(e: DragEvent): Promise<void> {
  dragging.value = false
  if (!d.value) return
  e.preventDefault()
  const file = imageFromTransfer(e.dataTransfer)
  const url = file ? null : dataUrlFromTransfer(e.dataTransfer)
  if (!file && !url) {
    flash.error(t('paste.error.dropUrl'))
    return
  }
  await saveBlob(file ?? (await blobFromDataUrl(url!)))
}

// right click on a source → More tools → "Select 2:1 region…" (host context menu)
let offEditRegion: (() => void) | null = null
onMounted(() => {
  window.addEventListener('paste', onPaste)
  offEditRegion = on(MSG_IMAGE_EDIT_REGION, (p) => {
    const name = (p as { name?: string } | undefined)?.name
    if (name) openRegion(name)
  })
})
onBeforeUnmount(() => {
  window.removeEventListener('paste', onPaste)
  offEditRegion?.()
})

async function install(image: string, processOnly: boolean): Promise<void> {
  try {
    const r: OperationResult = await tasks.install(image, processOnly)
    flash.status(r.status, `${t(`install.status.${r.status}`, r.status)}: ${r.summary}`)
  } catch (e) {
    flash.error(errorText(e))
  }
}

async function reinstall(s: InstalledSurface): Promise<void> {
  try {
    const r: OperationResult = await tasks.reinstall(s)
    flash.status(r.status, `${t(`install.status.${r.status}`, r.status)}: ${r.summary}`)
  } catch (e) {
    flash.error(errorText(e))
  }
}

async function removeImage(image: string): Promise<void> {
  try {
    const backup = await tasks.removeImage(image)
    flash.success(t('detail.removed', { name: image, backup }))
  } catch (e) {
    flash.error(errorText(e))
  }
}
</script>

<template>
  <n-empty
    v-if="!d"
    :description="t('detail.none')"
    style="margin-top: 15vh"
  />
  <n-space
    v-else
    vertical
    :size="16"
    data-test="layer-detail"
    class="detail"
    :class="{ dragging }"
    @dragover="onDragOver"
    @dragleave="dragging = false"
    @drop="onDrop"
  >
    <n-space
      align="center"
      :size="8"
    >
      <n-text
        strong
        style="font-size: 18px"
      >
        {{ d.summary.material }}
      </n-text>
      <n-tag :type="stateTagType(d.summary.state.kind)">
        {{ t(stateKey(d.summary.state.kind)) }}
      </n-tag>
      <n-text depth="3">
        {{ [d.summary.role, d.summary.map, d.blendOf ? t('detail.blendOf', { of: d.blendOf }) : null].filter(Boolean).join(' · ') }}
      </n-text>
    </n-space>

    <n-text depth="3">
      {{ d.summary.state.label }}
    </n-text>

    <n-space
      v-if="d.setpos"
      align="center"
      :size="8"
    >
      <n-code :code="d.setpos" />
      <n-button
        size="tiny"
        @click="copy('setpos', d.setpos)"
      >
        {{ copied === 'setpos' ? t('detail.copied') : t('detail.copySetpos') }}
      </n-button>
    </n-space>

    <div
      v-if="previews.length"
      class="previews"
    >
      <figure
        v-for="p in previews"
        :key="p.key"
      >
        <n-image
          :src="p.url"
          :alt="p.label"
          width="220"
          object-fit="cover"
        />
        <figcaption>{{ p.label }}</figcaption>
      </figure>
    </div>

    <n-card
      size="small"
      :title="t('detail.installed')"
      data-test="installed-card"
    >
      <template #header-extra>
        <n-space :size="6">
          <n-button
            size="small"
            data-test="open-addons"
            @click="showAddons = true"
          >
            {{ d.addonCandidates ? t('addons.open', { n: d.addonCandidates }) : t('addons.openNone') }}
          </n-button>
          <n-button
            size="small"
            data-test="open-polyhaven"
            @click="showPolyHaven = true"
          >
            {{ t('ph.open') }}
          </n-button>
          <n-button
            size="small"
            :loading="saving"
            data-test="paste-image"
            @click="pasteButton"
          >
            {{ t('paste.button') }}
          </n-button>
        </n-space>
      </template>
      <n-text
        depth="3"
        style="display: block; margin-bottom: 8px"
      >
        {{ t('detail.installedHint') }}
      </n-text>
      <n-text
        depth="3"
        style="display: block; margin-bottom: 8px"
      >
        {{ t('paste.hint', { name: d.nextImage }) }}
      </n-text>
      <n-text
        v-if="hl2Original"
        depth="3"
        style="display: block; margin-bottom: 8px"
        data-test="hl2-original"
      >
        {{ t('detail.hl2Original') }}
      </n-text>
      <n-text
        v-if="d.ratio === REGION_RATIO"
        depth="3"
        style="display: block; margin-bottom: 8px"
        data-test="region-paste-hint"
      >
        {{ t('region.pasteHint') }}
      </n-text>
      <n-text
        v-if="d.surfaces.length > 1"
        depth="3"
        style="display: block; margin-bottom: 8px"
      >
        {{ t('compare.hint') }}
      </n-text>
      <n-text
        v-if="!d.surfaces.length"
        depth="3"
      >
        {{ t('detail.noImages', { name: d.nextImage }) }}
      </n-text>
      <div class="surfaces">
        <div
          v-for="s in sources"
          :key="s.name"
          class="surface source"
          data-test="source-image"
        >
          <div class="thumb">
            <n-image
              :src="s.url"
              :alt="s.name"
              object-fit="contain"
              :img-props="thumbImg"
            />
            <n-popconfirm
              :positive-text="t('detail.removeYes')"
              :negative-text="t('detail.removeNo')"
              @positive-click="removeImage(s.name)"
            >
              <template #trigger>
                <n-button
                  class="remove"
                  size="tiny"
                  type="error"
                  circle
                  :disabled="blocked"
                  :title="t('detail.remove')"
                  :aria-label="t('detail.remove')"
                  data-test="remove-image"
                >
                  {{ t('detail.removeIcon') }}
                </n-button>
              </template>
              {{ t('detail.removeConfirm', { name: s.name }) }}
            </n-popconfirm>
          </div>
          <n-text
            class="name"
            :title="s.name"
          >
            {{ s.name }}
          </n-text>
          <div class="tags">
            <n-tag
              size="small"
              type="warning"
            >
              {{ t('region.sourceTag') }}
            </n-tag>
          </div>
          <div class="actions">
            <n-button
              size="small"
              type="primary"
              data-test="edit-region"
              @click="openRegion(s.name)"
            >
              {{ t('region.open') }}
            </n-button>
          </div>
        </div>
        <div
          v-for="s in tiles"
          :key="`${s.kind}:${s.name}`"
          class="surface"
          :class="{ deployed: s.state === 'deployed' }"
          :data-test="`installed-${s.kind}`"
        >
          <div class="thumb">
            <n-image
              v-if="s.url"
              :src="s.url"
              :alt="s.name"
              object-fit="contain"
              :img-props="thumbImg"
            />
            <n-text
              v-else
              depth="3"
            >
              {{ t(`detail.kind.${s.kind}`) }}
            </n-text>
            <n-popconfirm
              v-if="s.kind === 'image'"
              :positive-text="t('detail.removeYes')"
              :negative-text="t('detail.removeNo')"
              @positive-click="removeImage(s.name)"
            >
              <template #trigger>
                <n-button
                  class="remove"
                  size="tiny"
                  type="error"
                  circle
                  :disabled="blocked || isRunning(s.name, false) || isRunning(s.name, true)"
                  :title="t('detail.remove')"
                  :aria-label="t('detail.remove')"
                  data-test="remove-image"
                >
                  {{ t('detail.removeIcon') }}
                </n-button>
              </template>
              {{ s.name === d.summary.image ? t('detail.removeCurrent', { name: s.name }) : t('detail.removeConfirm', { name: s.name }) }}
            </n-popconfirm>
          </div>
          <n-text
            class="name"
            :strong="s.state === 'deployed'"
            :title="s.date ? `${s.name} · ${s.date}` : s.name"
          >
            {{ s.name }}
          </n-text>
          <div class="tags">
            <n-tag
              v-if="s.kind !== 'image'"
              size="small"
              :bordered="false"
              data-test="installed-kind"
            >
              {{ t(`detail.kind.${s.kind}`) }}
            </n-tag>
            <n-tag
              v-if="isRunning(s.name, false) || isRunning(s.name, true) || isReinstalling(s)"
              size="small"
              type="info"
              data-test="image-running"
            >
              {{
                isReinstalling(s)
                  ? t('detail.reinstalling')
                  : isRunning(s.name, true)
                    ? t('detail.processing')
                    : isProcessed(s.name)
                      ? t('detail.deployingOnly')
                      : t('detail.deploying')
              }}
            </n-tag>
            <n-tag
              v-else-if="showsTaskState(s)"
              size="small"
              :type="stateTagType(d.summary.state.kind)"
              :title="d.summary.state.label"
              data-test="image-current"
            >
              {{ t(stateKey(d.summary.state.kind)) }}
            </n-tag>
            <n-tag
              v-else
              size="small"
              :type="stateTypes[s.state]"
              :title="s.date ?? undefined"
              data-test="installed-state"
            >
              {{ t(`detail.istate.${s.state}`) }}
            </n-tag>
          </div>
          <div class="actions">
            <template v-if="s.kind === 'image'">
              <n-button
                size="small"
                type="primary"
                :disabled="blocked"
                :loading="isRunning(s.name, false)"
                data-test="install"
                @click="install(s.name, false)"
              >
                {{ isProcessed(s.name) ? t('detail.deployOnly') : t('detail.install') }}
              </n-button>
              <n-button
                size="small"
                :disabled="blocked"
                :loading="isRunning(s.name, true)"
                data-test="process-only"
                @click="install(s.name, true)"
              >
                {{ t('detail.processOnly') }}
              </n-button>
            </template>
            <n-button
              v-else-if="s.kind === 'polyhaven' && s.state === 'deployed'"
              size="small"
              data-test="installed-ph-open"
              @click="showPolyHaven = true"
            >
              {{ t('detail.phOpen') }}
            </n-button>
            <n-text
              v-else-if="s.kind === 'addon' && s.state === 'deployed'"
              depth="3"
              class="note"
            >
              {{ t('detail.addonDeployed') }}
            </n-text>
            <n-popconfirm
              v-else
              :positive-text="t('detail.reinstallYes')"
              :negative-text="t('detail.removeNo')"
              @positive-click="reinstall(s)"
            >
              <template #trigger>
                <n-button
                  size="small"
                  type="primary"
                  :disabled="blocked || s.available === false"
                  :loading="isReinstalling(s)"
                  :title="s.available === false ? t('detail.addonMissing') : undefined"
                  data-test="reinstall"
                >
                  {{ t('detail.reinstall') }}
                </n-button>
              </template>
              {{ t('detail.reinstallConfirm', { name: s.name }) }}
            </n-popconfirm>
          </div>
        </div>
      </div>
      <step-progress :active="!!tasks.running" />
      <n-alert
        v-if="host.status?.gameRunning"
        type="warning"
        style="margin-top: 8px"
      >
        {{ t('detail.gameRunning') }}
      </n-alert>
    </n-card>

    <compare-panel />

    <n-card
      size="small"
      :title="t('detail.prompt')"
    >
      <template #header-extra>
        <n-button
          v-if="d.prompt"
          size="small"
          type="primary"
          data-test="copy-prompt"
          @click="copy('prompt', promptText)"
        >
          {{ copied === 'prompt' ? t('detail.copied') : t('detail.copyPrompt') }}
        </n-button>
      </template>
      <n-text
        v-if="d.prompt && d.generatorNote && d.ratio === REGION_RATIO"
        depth="3"
        style="display: block; margin-bottom: 6px"
        data-test="generator-note"
      >
        {{ t('region.promptNote', { ratio: d.ratio }) }}
      </n-text>
      <n-text
        v-if="d.prompt && d.generatorNote"
        depth="3"
        style="display: block; margin-bottom: 6px"
        data-test="scale-note"
      >
        {{ t('detail.scaleNote') }}
      </n-text>
      <pre
        v-if="d.prompt"
        class="text"
      >{{ promptText }}</pre>
      <n-text
        v-else
        depth="3"
      >
        {{ t('detail.noPrompt') }}
      </n-text>
      <n-space
        align="center"
        :size="8"
        style="margin-top: 8px"
      >
        <n-text>{{ t('detail.saveAs') }}</n-text>
        <n-code :code="d.saveAs" />
        <n-button
          size="tiny"
          @click="copy('saveAs', d.saveAs)"
        >
          {{ copied === 'saveAs' ? t('detail.copied') : t('detail.copyPath') }}
        </n-button>
      </n-space>
      <n-text
        v-if="d.options.length"
        depth="3"
        style="display: block; margin-top: 6px"
      >
        {{ t('detail.options', { list: d.options.join(' ') }) }}
      </n-text>
      <prompt-refine />
    </n-card>
    <poly-haven-dialog v-model:show="showPolyHaven" />
    <addon-candidates-dialog v-model:show="showAddons" />
    <region-editor
      v-model:show="showRegion"
      :image="regionImage"
    />

    <n-collapse>
      <n-collapse-item
        v-if="d.layerText"
        :title="t('detail.layerText')"
        name="layer"
      >
        <pre class="text">{{ d.layerText }}</pre>
      </n-collapse-item>
      <n-collapse-item
        v-if="d.log"
        :title="t('detail.log')"
        name="log"
      >
        <pre class="text">{{ d.log }}</pre>
      </n-collapse-item>
    </n-collapse>
  </n-space>
</template>

<style scoped>
.detail.dragging { outline: 2px dashed var(--al-accent); outline-offset: 4px; border-radius: 6px; }
.previews { display: flex; flex-wrap: wrap; gap: 12px; }
.previews figure { margin: 0; display: flex; flex-direction: column; gap: 4px; }
.previews figcaption { font-size: 12px; opacity: 0.7; }
/* equal tiles: fixed thumbnail box (whole image centred both ways), one-line name, tag row, buttons at the bottom */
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
.note { font-size: 12px; text-align: center; }
.actions { margin-top: auto; display: flex; gap: 4px; justify-content: center; flex-wrap: wrap; }
.thumb .remove { position: absolute; top: 4px; right: 4px; opacity: 0; transition: opacity 0.15s; }
.thumb:hover .remove, .thumb .remove:focus-visible { opacity: 1; }
.text { white-space: pre-wrap; overflow-wrap: anywhere; margin: 0; font-family: Consolas, monospace; font-size: 12px; max-height: 360px; overflow: auto; }
</style>
