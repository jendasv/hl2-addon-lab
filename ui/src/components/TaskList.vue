<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import { NEmpty, NInput, NSelect, NSpace, NSpin, NTag, NText } from 'naive-ui'
import { computed } from 'vue'
import { useTasksStore } from '../stores/tasks'
import { stateKey, stateTagType } from './stateTag'

const { t } = useI18n()
const tasks = useTasksStore()

const stateOptions = computed(() => tasks.kinds.map((k) => ({ value: k.kind, label: t(stateKey(k.kind)) })))
const mapOptions = computed(() => tasks.maps.map((m) => ({ value: m, label: m })))

function isSelected(folder: string, material: string): boolean {
  return tasks.selected?.folder === folder && tasks.selected?.material === material
}
</script>

<template>
  <div class="task-list">
    <n-space
      vertical
      :size="8"
      class="filters"
    >
      <n-input
        v-model:value="tasks.filters.search"
        clearable
        size="small"
        data-test="task-search"
        :placeholder="t('tasks.search')"
      />
      <n-space :size="8">
        <n-select
          v-model:value="tasks.filters.state"
          clearable
          size="small"
          style="width: 190px"
          :options="stateOptions"
          :placeholder="t('tasks.filterState')"
        />
        <n-select
          v-model:value="tasks.filters.map"
          clearable
          size="small"
          style="width: 150px"
          :options="mapOptions"
          :placeholder="t('tasks.filterMap')"
        />
      </n-space>
    </n-space>
    <n-spin :show="tasks.loading">
      <n-empty
        v-if="!tasks.filtered.length"
        :description="tasks.folders.length ? t('tasks.noMatch') : t('tasks.empty')"
        style="margin-top: 10vh"
      />
      <div
        v-for="f in tasks.filtered"
        :key="f.folder"
        class="folder"
      >
        <n-text
          depth="3"
          class="folder-name"
        >
          {{ f.folder }}
        </n-text>
        <button
          v-for="l in f.layers"
          :key="l.material"
          type="button"
          class="layer"
          :class="{ selected: isSelected(f.folder, l.material) }"
          data-test="task-layer"
          @click="tasks.select(f.folder, l.material)"
        >
          <img
            v-if="l.thumb"
            :src="l.thumb"
            alt=""
            class="thumb"
          >
          <div
            v-else
            class="thumb"
          />
          <div class="layer-text">
            <n-text strong>
              {{ l.material }}
            </n-text>
            <n-space
              :size="4"
              align="center"
            >
              <n-tag
                size="small"
                :type="stateTagType(l.state.kind)"
                :title="l.state.label"
              >
                {{ t(stateKey(l.state.kind)) }}
              </n-tag>
              <n-text
                v-if="l.map"
                depth="3"
              >
                {{ l.map }}
              </n-text>
            </n-space>
          </div>
        </button>
      </div>
    </n-spin>
  </div>
</template>

<style scoped>
.task-list { display: flex; flex-direction: column; gap: 12px; }
.folder { margin-bottom: 12px; }
.folder-name { display: block; font-size: 12px; margin: 0 0 4px 2px; }
.layer {
  display: flex; gap: 10px; align-items: center; width: 100%; padding: 6px; margin-bottom: 4px;
  border: 1px solid var(--al-border); border-radius: 6px; background: transparent; color: inherit; cursor: pointer; text-align: left;
}
.layer:hover { border-color: var(--al-accent); }
.layer.selected { border-color: var(--al-accent); background: var(--al-selected); }
.thumb { width: 56px; height: 56px; object-fit: cover; border-radius: 4px; flex: none; background: var(--al-border); }
.layer-text { display: flex; flex-direction: column; gap: 4px; min-width: 0; overflow-wrap: anywhere; }
</style>
