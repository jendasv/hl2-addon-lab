<script setup lang="ts">
import { computed, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { NAlert, NButton, NCard, NCode, NCollapse, NCollapseItem, NEmpty, NImage, NSpace, NTag, NText } from 'naive-ui'
import { RpcError } from '../host/rpc'
import { promptForClipboard, useTasksStore, type OperationResult } from '../stores/tasks'
import { useHostStore } from '../stores/host'
import { stateKey, stateTagType } from './stateTag'

const { t } = useI18n()
const tasks = useTasksStore()
const host = useHostStore()

const d = computed(() => tasks.detail)
const copied = ref<string | null>(null)
const result = ref<{ ok: boolean; text: string } | null>(null)

const previews = computed(() => {
  const imgs = d.value?.images ?? {}
  return (['hl2', 'game', 'new', 'screen'] as const)
    .filter((k) => imgs[k])
    .map((k) => ({ key: k, url: imgs[k]!, label: t(`detail.image.${k}`) }))
})

const blocked = computed(() => !!tasks.running || !!host.status?.busy)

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
  return String(e)
}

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
          @click="copy('prompt', promptForClipboard(d.prompt))"
        >
          {{ copied === 'prompt' ? t('detail.copied') : t('detail.copyPrompt') }}
        </n-button>
      </template>
      <pre
        v-if="d.prompt"
        class="text"
      >{{ promptForClipboard(d.prompt) }}</pre>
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
    </n-card>

    <n-card
      size="small"
      :title="t('detail.images')"
    >
      <n-text
        v-if="!d.surfaces.length"
        depth="3"
      >
        {{ t('detail.noImages', { name: d.nextImage }) }}
      </n-text>
      <div class="surfaces">
        <div
          v-for="s in d.surfaces"
          :key="s.name"
          class="surface"
        >
          <n-image
            :src="s.url"
            :alt="s.name"
            width="160"
            object-fit="cover"
          />
          <n-text>{{ s.name }}</n-text>
          <n-space :size="4">
            <n-button
              size="small"
              type="primary"
              :disabled="blocked"
              :loading="tasks.running === d.summary.material"
              data-test="install"
              @click="install(s.name, false)"
            >
              {{ t('detail.install') }}
            </n-button>
            <n-button
              size="small"
              :disabled="blocked"
              @click="install(s.name, true)"
            >
              {{ t('detail.processOnly') }}
            </n-button>
          </n-space>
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
.previews { display: flex; flex-wrap: wrap; gap: 12px; }
.previews figure { margin: 0; display: flex; flex-direction: column; gap: 4px; }
.previews figcaption { font-size: 12px; opacity: 0.7; }
.surfaces { display: flex; flex-wrap: wrap; gap: 12px; }
.surface { display: flex; flex-direction: column; gap: 4px; }
.text { white-space: pre-wrap; overflow-wrap: anywhere; margin: 0; font-family: Consolas, monospace; font-size: 12px; max-height: 360px; overflow: auto; }
</style>
