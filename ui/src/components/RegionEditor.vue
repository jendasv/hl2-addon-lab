<script setup lang="ts">
import { computed, onBeforeUnmount, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { NAlert, NButton, NModal, NSpace, NSpin, NText } from 'naive-ui'
import { RpcError, call } from '../host/rpc'
import { useTasksStore, type SavedImage, type SurfaceImage } from '../stores/tasks'
import { halfPreset, maxFrame, moveFrame, resizeFromCorner, type Corner, type Frame } from './regionFrame'

/**
 * Region editor for a pasted source `<stem>_zdroj_NN.png` of a 2:1 layer: a 2:1 frame (drag to move, corners to resize
 * with the ratio kept), presets for the top / bottom variant, Confirm cuts the frame on the host (`image.crop`) into the
 * next ordinary `<stem>_NN.png`; the editor stays open so the other half can be cut too.
 */
const open = defineModel<boolean>('show', { required: true })
const props = defineProps<{ image: SurfaceImage | null }>()

const { t } = useI18n()
const tasks = useTasksStore()

const size = ref<{ width: number; height: number } | null>(null)
const rows = ref<number[] | undefined>(undefined)
const frame = ref<Frame | null>(null)
const loading = ref(false)
const saving = ref(false)
const result = ref<{ ok: boolean; text: string } | null>(null)
const shown = ref<HTMLImageElement | null>(null)
const scale = ref(1)
const corners: Corner[] = ['nw', 'ne', 'sw', 'se']

function errorText(e: unknown): string {
  return e instanceof RpcError ? `${t(`rpc.error.${e.code}`)} ${e.message}`.trim() : String(e)
}

function layer(): { folder: string; material: string } {
  const s = tasks.selected
  if (!s) throw new Error('no layer selected')
  return s
}

async function load(): Promise<void> {
  size.value = null
  frame.value = null
  rows.value = undefined
  result.value = null
  if (!props.image) return
  loading.value = true
  try {
    const r = await call<{ width: number; height: number; rows: number[] }>('image.rows', { ...layer(), image: props.image.name })
    size.value = { width: r.width, height: r.height }
    rows.value = r.rows
    frame.value = halfPreset('bottom', r.width, r.height, r.rows)
  } catch (e) {
    result.value = { ok: false, text: errorText(e) }
  } finally {
    loading.value = false
  }
}

watch(
  () => [open.value, props.image?.name] as const,
  ([isOpen]) => {
    if (isOpen) void load()
  },
  { immediate: true },
)

function measure(): void {
  const img = shown.value
  if (img && size.value) scale.value = img.clientWidth / size.value.width || 1
}

let observer: ResizeObserver | null = null
watch(shown, (img) => {
  observer?.disconnect()
  if (img && typeof ResizeObserver !== 'undefined') {
    observer = new ResizeObserver(measure)
    observer.observe(img)
  }
})
onBeforeUnmount(() => observer?.disconnect())

const frameStyle = computed(() => {
  const f = frame.value
  if (!f) return {}
  const s = scale.value
  return { left: `${f.x * s}px`, top: `${f.y * s}px`, width: `${f.w * s}px`, height: `${f.h * s}px` }
})

let drag: { mode: 'move' | Corner; start: Frame; cx: number; cy: number } | null = null

function startDrag(e: PointerEvent, mode: 'move' | Corner): void {
  if (!frame.value || saving.value) return
  e.preventDefault()
  e.stopPropagation()
  ;(e.currentTarget as HTMLElement).setPointerCapture?.(e.pointerId)
  drag = { mode, start: { ...frame.value }, cx: e.clientX, cy: e.clientY }
}

function onDrag(e: PointerEvent): void {
  if (!drag || !size.value) return
  const dx = (e.clientX - drag.cx) / scale.value
  const dy = (e.clientY - drag.cy) / scale.value
  const { width, height } = size.value
  frame.value = drag.mode === 'move'
    ? moveFrame(drag.start, dx, dy, width, height)
    : resizeFromCorner(drag.start, drag.mode, dx, dy, width, height)
}

function endDrag(): void {
  drag = null
}

function preset(which: 'top' | 'bottom' | 'all'): void {
  if (!size.value) return
  const { width, height } = size.value
  frame.value = which === 'all' ? maxFrame(width, height) : halfPreset(which, width, height, rows.value)
}

async function confirm(): Promise<void> {
  if (!frame.value || !props.image) return
  saving.value = true
  result.value = null
  try {
    const r = await call<SavedImage>('image.crop', { ...layer(), image: props.image.name, ...frame.value })
    await tasks.loadDetail()
    result.value = { ok: true, text: t('region.saved', { name: r.name, w: r.width, h: r.height }) }
  } catch (e) {
    result.value = { ok: false, text: errorText(e) }
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <n-modal
    v-model:show="open"
    preset="card"
    :title="t('region.title', { name: image?.name ?? '' })"
    style="width: min(1100px, 96vw)"
    data-test="region-editor"
  >
    <n-space
      vertical
      :size="10"
    >
      <n-text depth="3">
        {{ t('region.hint') }}
      </n-text>
      <n-spin :show="loading">
        <div
          v-if="image"
          class="stage"
          @pointermove="onDrag"
          @pointerup="endDrag"
          @pointercancel="endDrag"
        >
          <img
            ref="shown"
            :src="image.url"
            :alt="image.name"
            draggable="false"
            @load="measure"
          >
          <div
            v-if="frame"
            class="frame"
            :style="frameStyle"
            data-test="region-frame"
            @pointerdown="startDrag($event, 'move')"
          >
            <span
              v-for="c in corners"
              :key="c"
              :class="['handle', c]"
              :data-test="`region-handle-${c}`"
              @pointerdown="startDrag($event, c)"
            />
          </div>
        </div>
      </n-spin>
      <n-text
        v-if="frame"
        depth="3"
        data-test="region-info"
      >
        {{ t('region.info', { x: frame.x, y: frame.y, w: frame.w, h: frame.h }) }}
      </n-text>
      <n-alert
        v-if="result"
        :type="result.ok ? 'success' : 'error'"
        closable
        @close="result = null"
      >
        {{ result.text }}
      </n-alert>
    </n-space>
    <template #footer>
      <n-space justify="space-between">
        <n-space :size="6">
          <n-button
            :disabled="!size || saving"
            data-test="region-top"
            @click="preset('top')"
          >
            {{ t('region.top') }}
          </n-button>
          <n-button
            :disabled="!size || saving"
            data-test="region-bottom"
            @click="preset('bottom')"
          >
            {{ t('region.bottom') }}
          </n-button>
          <n-button
            :disabled="!size || saving"
            data-test="region-all"
            @click="preset('all')"
          >
            {{ t('region.all') }}
          </n-button>
        </n-space>
        <n-space :size="6">
          <n-button
            type="primary"
            :disabled="!frame"
            :loading="saving"
            data-test="region-confirm"
            @click="confirm"
          >
            {{ t('region.confirm') }}
          </n-button>
          <n-button
            data-test="region-close"
            @click="open = false"
          >
            {{ t('region.close') }}
          </n-button>
        </n-space>
      </n-space>
    </template>
  </n-modal>
</template>

<style scoped>
.stage { position: relative; overflow: hidden; line-height: 0; user-select: none; touch-action: none; max-width: 100%; width: fit-content; margin: 0 auto; }
.stage img { display: block; max-width: 100%; max-height: 70vh; }
.frame { position: absolute; box-sizing: border-box; border: 2px solid var(--al-accent, #63e2b7); box-shadow: 0 0 0 9999px rgba(0, 0, 0, 0.55); cursor: move; }
.handle { position: absolute; width: 14px; height: 14px; background: var(--al-accent, #63e2b7); border: 2px solid #101014; border-radius: 3px; }
.handle.nw { left: -8px; top: -8px; cursor: nwse-resize; }
.handle.se { right: -8px; bottom: -8px; cursor: nwse-resize; }
.handle.ne { right: -8px; top: -8px; cursor: nesw-resize; }
.handle.sw { left: -8px; bottom: -8px; cursor: nesw-resize; }
</style>
