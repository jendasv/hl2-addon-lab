<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { NButton, NCard, NEmpty, NRadioButton, NRadioGroup, NSelect, NSlider, NSpace } from 'naive-ui'
import { useTasksStore } from '../stores/tasks'
import { compareSources, defaultPair } from './compare'
import CompareDialog, { type CompareMode } from './CompareDialog.vue'

const { t } = useI18n()
const tasks = useTasksStore()

const mode = ref<CompareMode>('slider')
const big = ref(false)
const left = ref<string | null>(null)
const right = ref<string | null>(null)
const split = ref(50)

const sources = computed(() => compareSources(tasks.detail))
const options = computed(() => sources.value.map((s) => ({ value: s.key, label: t(s.labelKey, s.labelParams ?? {}) })))
const url = (key: string | null) => sources.value.find((s) => s.key === key)?.url ?? null

// new layer (or its images changed): keep the choice when it still exists, otherwise hl2 vs. new
watch(
  () => sources.value.map((s) => s.key).join('|'),
  () => {
    const keys = sources.value.map((s) => s.key)
    const [l, r] = defaultPair(sources.value)
    if (!left.value || !keys.includes(left.value)) left.value = l
    if (!right.value || !keys.includes(right.value)) right.value = r
  },
  { immediate: true },
)
</script>

<template>
  <n-card
    size="small"
    :title="t('compare.title')"
    data-test="compare"
  >
    <template #header-extra>
      <n-button
        size="small"
        style="margin-right: 8px"
        :disabled="sources.length < 1"
        data-test="compare-2k"
        @click="big = true"
      >
        {{ t('compare.open2k') }}
      </n-button>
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
    </template>
    <n-empty
      v-if="sources.length < 1"
      :description="t('compare.none')"
    />
    <n-space
      v-else
      vertical
      :size="8"
    >
      <n-space :size="8">
        <n-select
          v-model:value="left"
          size="small"
          style="width: 220px"
          :options="options"
          data-test="compare-left"
        />
        <n-select
          v-if="mode !== 'tile'"
          v-model:value="right"
          size="small"
          style="width: 220px"
          :options="options"
          data-test="compare-right"
        />
      </n-space>

      <template v-if="mode === 'slider'">
        <div
          class="stage"
          data-test="compare-slider"
        >
          <img
            v-if="url(right)"
            :src="url(right)!"
            alt=""
          >
          <img
            v-if="url(left)"
            :src="url(left)!"
            alt=""
            class="top"
            :style="{ clipPath: `inset(0 ${100 - split}% 0 0)` }"
          >
          <div
            class="line"
            :style="{ left: `${split}%` }"
          />
        </div>
        <n-slider
          v-model:value="split"
          :min="0"
          :max="100"
          :tooltip="false"
          style="max-width: 512px"
        />
      </template>

      <div
        v-else-if="mode === 'side'"
        class="side"
      >
        <img
          v-if="url(left)"
          :src="url(left)!"
          alt=""
        >
        <img
          v-if="url(right)"
          :src="url(right)!"
          alt=""
        >
      </div>

      <div
        v-else
        class="tile"
        data-test="compare-tile"
        :style="{ backgroundImage: url(left) ? `url('${url(left)}')` : 'none' }"
      />
    </n-space>
    <compare-dialog
      v-model:show="big"
      v-model:mode="mode"
      v-model:left="left"
      v-model:right="right"
      v-model:split="split"
      :sources="sources"
      :options="options"
    />
  </n-card>
</template>

<style scoped>
.stage { position: relative; width: 100%; max-width: 512px; aspect-ratio: 1; overflow: hidden; border-radius: 4px; background: var(--al-border); }
.stage img { position: absolute; inset: 0; width: 100%; height: 100%; object-fit: cover; }
.line { position: absolute; top: 0; bottom: 0; width: 2px; background: #fff; box-shadow: 0 0 3px #000; pointer-events: none; }
.side { display: flex; flex-wrap: wrap; gap: 8px; }
.side img { width: calc(50% - 4px); min-width: 240px; max-width: 512px; aspect-ratio: 1; object-fit: cover; border-radius: 4px; }
.tile { width: 100%; max-width: 600px; aspect-ratio: 1; background-repeat: repeat; background-size: 33.3333% 33.3333%; border-radius: 4px; }
</style>
