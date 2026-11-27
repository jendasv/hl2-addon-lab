<script setup lang="ts">
import { computed, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { NModal, NRadioButton, NRadioGroup, NSelect, NSlider, NSpace } from 'naive-ui'
import type { CompareSource } from './compare'

export type CompareMode = 'slider' | 'side' | 'tile'

/** Large (2048 px) view of the comparison card; mode, sources and split are shared with the card. */
const props = defineProps<{ sources: CompareSource[]; options: { value: string; label: string }[]; title?: string }>()
const open = defineModel<boolean>('show', { required: true })
const mode = defineModel<CompareMode>('mode', { required: true })
const left = defineModel<string | null>('left', { required: true })
const right = defineModel<string | null>('right', { required: true })
const split = defineModel<number>('split', { required: true })

const { t } = useI18n()
const size = ref<'2k' | 'fit'>('2k')
const smoothing = ref<'smooth' | 'pixelated'>('smooth')

const url = (key: string | null) => props.sources.find((s) => s.key === key)?.url ?? null
const edge = computed(() => (size.value === '2k' ? '2048px' : 'min(100%, calc(90vh - 160px))'))
const rendering = computed(() => (smoothing.value === 'pixelated' ? 'pixelated' as const : 'auto' as const))
const stageStyle = computed(() => ({ width: edge.value, imageRendering: rendering.value }))
// side by side: 2048 px each (scrolls), or both halves of the window
const sideImgStyle = computed(() => ({
  width: size.value === '2k' ? '2048px' : 'min(calc(50% - 4px), calc(90vh - 160px))',
  imageRendering: rendering.value,
}))

// drag the split line directly on the image
const dragging = ref(false)
function moveSplit(e: PointerEvent) {
  if (!dragging.value) return
  const r = (e.currentTarget as HTMLElement).getBoundingClientRect()
  if (r.width > 0) split.value = Math.min(100, Math.max(0, Math.round(((e.clientX - r.left) / r.width) * 1000) / 10))
}
function startSplit(e: PointerEvent) {
  dragging.value = true
  ;(e.currentTarget as HTMLElement).setPointerCapture?.(e.pointerId)
  moveSplit(e)
}
</script>

<template>
  <n-modal
    v-model:show="open"
    preset="card"
    :title="title ?? t('compare.dialogTitle')"
    style="width: 98vw"
    data-test="compare-dialog"
  >
    <n-space
      vertical
      :size="8"
    >
      <n-space
        :size="12"
        align="center"
      >
        <n-radio-group
          v-model:value="mode"
          size="small"
        >
          <n-radio-button value="slider">
            {{ t('compare.slider') }}
          </n-radio-button>
          <n-radio-button value="side">
            {{ t('compare.side') }}
          </n-radio-button>
          <n-radio-button value="tile">
            {{ t('compare.tile') }}
          </n-radio-button>
        </n-radio-group>
        <n-select
          v-model:value="left"
          size="small"
          style="width: 220px"
          :options="options"
        />
        <n-select
          v-if="mode !== 'tile'"
          v-model:value="right"
          size="small"
          style="width: 220px"
          :options="options"
        />
        <span>{{ t('compare.size') }}</span>
        <n-radio-group
          v-model:value="size"
          size="small"
        >
          <n-radio-button
            value="2k"
            data-test="compare-size-2k"
          >
            {{ t('compare.size2k') }}
          </n-radio-button>
          <n-radio-button
            value="fit"
            data-test="compare-size-fit"
          >
            {{ t('compare.sizeFit') }}
          </n-radio-button>
        </n-radio-group>
        <span>{{ t('compare.smoothing') }}</span>
        <n-radio-group
          v-model:value="smoothing"
          size="small"
        >
          <n-radio-button value="smooth">
            {{ t('compare.smooth') }}
          </n-radio-button>
          <n-radio-button value="pixelated">
            {{ t('compare.pixelated') }}
          </n-radio-button>
        </n-radio-group>
      </n-space>
      <n-slider
        v-if="mode === 'slider'"
        v-model:value="split"
        :min="0"
        :max="100"
        :step="0.1"
        :tooltip="false"
      />

      <div class="scroll">
        <div
          v-if="mode === 'slider'"
          class="stage"
          :style="stageStyle"
          data-test="compare-dialog-slider"
          @pointerdown="startSplit"
          @pointermove="moveSplit"
          @pointerup="dragging = false"
          @pointercancel="dragging = false"
        >
          <img
            v-if="url(right)"
            :src="url(right)!"
            alt=""
            draggable="false"
          >
          <img
            v-if="url(left)"
            :src="url(left)!"
            alt=""
            class="top"
            draggable="false"
            :style="{ clipPath: `inset(0 ${100 - split}% 0 0)` }"
          >
          <div
            class="line"
            :style="{ left: `${split}%` }"
          />
        </div>

        <div
          v-else-if="mode === 'side'"
          class="side"
          :class="{ wide: size === '2k' }"
        >
          <img
            v-if="url(left)"
            :src="url(left)!"
            alt=""
            :style="sideImgStyle"
          >
          <img
            v-if="url(right)"
            :src="url(right)!"
            alt=""
            :style="sideImgStyle"
          >
        </div>

        <div
          v-else
          class="tile"
          data-test="compare-dialog-tile"
          :style="{ ...stageStyle, backgroundImage: url(left) ? `url('${url(left)}')` : 'none' }"
        />
      </div>
    </n-space>
  </n-modal>
</template>

<style scoped>
.scroll { max-height: calc(90vh - 160px); overflow: auto; }
.stage { position: relative; aspect-ratio: 1; overflow: hidden; background: var(--al-border); cursor: ew-resize; touch-action: none; user-select: none; }
.stage img { position: absolute; inset: 0; width: 100%; height: 100%; object-fit: cover; pointer-events: none; }
.line { position: absolute; top: 0; bottom: 0; width: 2px; background: #fff; box-shadow: 0 0 3px #000; pointer-events: none; }
.side { display: flex; gap: 8px; }
.side.wide { width: max-content; }
.side img { flex: none; aspect-ratio: 1; object-fit: cover; }
.tile { aspect-ratio: 1; background-repeat: repeat; background-size: 33.3333% 33.3333%; }
</style>
