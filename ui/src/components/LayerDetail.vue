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
  promptForClipboard,
  useTasksStore,
  type OperationResult,
  type SurfaceImage,
} from '../stores/tasks'
import { useHostStore } from '../stores/host'
import { on } from '../host/bridge'
import ComparePanel from './ComparePanel.vue'
import PromptRefine from './PromptRefine.vue'
import PolyHavenDialog from './PolyHavenDialog.vue'
import RegionEditor from './RegionEditor.vue'
import { stateKey, stateTagType } from './stateTag'

const { t } = useI18n()
const tasks = useTasksStore()
const host = useHostStore()

const d = computed(() => tasks.detail)
const copied = ref<string | null>(null)
const result = ref<{ ok: boolean; text: string } | null>(null)
const showPolyHaven = ref(false)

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
  result.value = null
  saving.value = true
  try {
    if (!blob) throw new ImageInputError('noImage')
    const r = await tasks.saveImage(await pngBase64(blob))
    const args = { path: r.path, w: r.width, h: r.height }
    result.value = { ok: true, text: r.source ? t('paste.savedSource', args) : t('paste.saved', args) }
    if (r.source) openRegion(r.name)
  } catch (e) {
    result.value = { ok: false, text: errorText(e) }
  } finally {
    saving.value = false
  }
}

async function pasteButton(): Promise<void> {
  try {
    await saveBlob(await imageFromClipboard())
  } catch (e) {
    result.value = { ok: false, text: errorText(e) }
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
    result.value = { ok: false, text: t('paste.error.dropUrl') }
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
  result.value = null
  try {
    const r: OperationResult = await tasks.install(image, processOnly)
    const ok = r.status === 'Deployed' || r.status === 'Processed'
    result.value = { ok, text: `${t(`install.status.${r.status}`, r.status)}: ${r.summary}` }
  } catch (e) {
    result.value = { ok: false, text: errorText(e) }
  }
}

async function removeImage(image: string): Promise<void> {
  result.value = null
  try {
    const backup = await tasks.removeImage(image)
    result.value = { ok: true, text: t('detail.removed', { name: image, backup }) }
  } catch (e) {
    result.value = { ok: false, text: errorText(e) }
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

    <n-card
      size="small"
      :title="t('detail.images')"
    >
      <template #header-extra>
        <n-space :size="6">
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
        {{ t('paste.hint', { name: d.nextImage }) }}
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
          v-for="s in d.surfaces"
          :key="s.name"
          class="surface"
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
            :strong="s.name === d.summary.image"
            :title="s.name"
          >
            {{ s.name }}
          </n-text>
          <div class="tags">
            <n-tag
              v-if="isRunning(s.name, false) || isRunning(s.name, true)"
              size="small"
              type="info"
              data-test="image-running"
            >
              {{ isRunning(s.name, true) ? t('detail.processing') : isProcessed(s.name) ? t('detail.deployingOnly') : t('detail.deploying') }}
            </n-tag>
            <n-tag
              v-else-if="s.name === d.summary.image"
              size="small"
              :type="stateTagType(d.summary.state.kind)"
              :title="d.summary.state.label"
              data-test="image-current"
            >
              {{ t(stateKey(d.summary.state.kind)) }}
            </n-tag>
          </div>
          <div class="actions">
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
          </div>
        </div>
      </div>
      <n-alert
        v-if="result"
        :type="result.ok ? 'success' : 'error'"
        style="margin-top: 8px"
        closable
        @close="result = null"
      >
        {{ result.text }}
      </n-alert>
      <n-alert
        v-if="host.status?.gameRunning"
        type="warning"
        style="margin-top: 8px"
      >
        {{ t('detail.gameRunning') }}
      </n-alert>
    </n-card>

    <compare-panel />
    <poly-haven-dialog v-model:show="showPolyHaven" />
    <region-editor
      v-model:show="showRegion"
      :image="regionImage"
    />

    <n-collapse>
      <n-collapse-item
        v-if="d.reserve"
        :title="t('detail.reserve')"
        name="reserve"
      >
        <pre class="text">{{ d.reserve }}</pre>
      </n-collapse-item>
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
.tags { min-height: 22px; display: flex; align-items: center; justify-content: center; }
.actions { margin-top: auto; display: flex; gap: 4px; justify-content: center; flex-wrap: wrap; }
.thumb .remove { position: absolute; top: 4px; right: 4px; opacity: 0; transition: opacity 0.15s; }
.thumb:hover .remove, .thumb .remove:focus-visible { opacity: 1; }
.text { white-space: pre-wrap; overflow-wrap: anywhere; margin: 0; font-family: Consolas, monospace; font-size: 12px; max-height: 360px; overflow: auto; }
</style>
