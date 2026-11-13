<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { NAlert, NButton, NCard, NDynamicTags, NForm, NFormItem, NInput, NSelect, NSpace, NSpin, NSwitch, NText } from 'naive-ui'
import { RpcError, call } from '../host/rpc'
import LanguageSwitcher from './LanguageSwitcher.vue'

/** Mirrors `AddonLab.Host.Ui.SettingsView` / `SettingsInfo`. */
interface SettingsView {
  paths: { addonlabRoot: string; customSrc: string; game: string; workshop: string; tasks: string; python: string }
  ai: {
    upscalerModel: string
    upscayl: string
    gpu: boolean
    agent: { provider: string; executable: string; model: string; extraArgs: string[]; autoRefine: boolean }
  }
}

interface ModelView {
  id: string
  name: string
  upscayl: boolean
  sizeMb: number
  license: string
  state: string
}

interface SettingsInfo {
  settings: SettingsView
  missingPaths: string[]
  secrets: Record<string, boolean>
  models: ModelView[]
  file: string
}

const PATH_KEYS = ['addonlabRoot', 'customSrc', 'game', 'workshop', 'tasks', 'python'] as const

const { t } = useI18n()
const info = ref<SettingsInfo | null>(null)
const form = ref<SettingsView | null>(null)
const openaiKey = ref('')
const loading = ref(false)
const saving = ref(false)
const message = ref<{ ok: boolean; text: string } | null>(null)

const modelOptions = computed(() =>
  (info.value?.models ?? []).map((m) => ({
    value: m.id,
    label: m.upscayl
      ? t('settings.modelOptionUpscayl', { name: m.name, state: t(`settings.modelState.${m.state}`), license: m.license })
      : t('settings.modelOption', { name: m.name, state: t(`settings.modelState.${m.state}`), size: m.sizeMb, license: m.license }),
  })),
)
const dirty = computed(() => JSON.stringify(form.value) !== JSON.stringify(info.value?.settings) || openaiKey.value !== '')

function errorText(e: unknown): string {
  return e instanceof RpcError ? `${t(`rpc.error.${e.code}`)} ${e.message}`.trim() : String(e)
}

function take(i: SettingsInfo): void {
  info.value = i
  form.value = JSON.parse(JSON.stringify(i.settings)) as SettingsView
}

async function load(): Promise<void> {
  loading.value = true
  try {
    take(await call<SettingsInfo>('settings.get'))
  } catch (e) {
    message.value = { ok: false, text: errorText(e) }
  } finally {
    loading.value = false
  }
}

async function save(): Promise<void> {
  if (!form.value) return
  saving.value = true
  message.value = null
  try {
    const secrets = openaiKey.value !== '' ? { openai: openaiKey.value } : undefined
    take(await call<SettingsInfo>('settings.save', { settings: form.value, secrets }))
    openaiKey.value = ''
    message.value = { ok: true, text: t('settings.saved') }
  } catch (e) {
    message.value = { ok: false, text: errorText(e) }
  } finally {
    saving.value = false
  }
}

async function removeKey(): Promise<void> {
  if (!form.value) return
  try {
    take(await call<SettingsInfo>('settings.save', { settings: form.value, secrets: { openai: '' } }))
    message.value = { ok: true, text: t('settings.keyRemoved') }
  } catch (e) {
    message.value = { ok: false, text: errorText(e) }
  }
}

const missing = (key: string) => info.value?.missingPaths.includes(key) ?? false

onMounted(load)
</script>

<template>
  <n-spin :show="loading">
    <n-space
      v-if="form && info"
      vertical
      :size="16"
      style="max-width: 900px"
      data-test="settings"
    >
      <n-alert type="info">
        {{ t('settings.restartNote', { file: info.file }) }}
      </n-alert>

      <n-card
        size="small"
        :title="t('settings.language')"
      >
        <language-switcher />
      </n-card>

      <n-card
        size="small"
        :title="t('settings.paths')"
      >
        <n-form
          label-placement="left"
          label-width="170"
          size="small"
        >
          <n-form-item
            v-for="k in PATH_KEYS"
            :key="k"
            :label="t(`settings.path.${k}`)"
            :validation-status="missing(`paths.${k}`) ? 'warning' : undefined"
            :feedback="missing(`paths.${k}`) ? t('settings.missing') : undefined"
          >
            <n-input
              v-model:value="form.paths[k]"
              :data-test="`path-${k}`"
            />
          </n-form-item>
        </n-form>
      </n-card>

      <n-card
        size="small"
        :title="t('settings.upscaler')"
      >
        <n-form
          label-placement="left"
          label-width="170"
          size="small"
        >
          <n-form-item :label="t('settings.model')">
            <n-select
              v-model:value="form.ai.upscalerModel"
              :options="modelOptions"
              data-test="upscaler-model"
            />
          </n-form-item>
          <n-form-item
            :label="t('settings.upscayl')"
            :validation-status="missing('ai.upscayl') ? 'warning' : undefined"
            :feedback="missing('ai.upscayl') ? t('settings.missing') : undefined"
          >
            <n-input v-model:value="form.ai.upscayl" />
          </n-form-item>
          <n-form-item :label="t('settings.gpu')">
            <n-switch v-model:value="form.ai.gpu" />
          </n-form-item>
        </n-form>
      </n-card>

      <n-card
        size="small"
        :title="t('settings.agent')"
      >
        <n-form
          label-placement="left"
          label-width="170"
          size="small"
        >
          <n-form-item :label="t('settings.agentProvider')">
            <n-input v-model:value="form.ai.agent.provider" />
          </n-form-item>
          <n-form-item :label="t('settings.agentExecutable')">
            <n-input v-model:value="form.ai.agent.executable" />
          </n-form-item>
          <n-form-item :label="t('settings.agentModel')">
            <n-input
              v-model:value="form.ai.agent.model"
              data-test="agent-model"
            />
          </n-form-item>
          <n-form-item :label="t('settings.agentArgs')">
            <n-dynamic-tags v-model:value="form.ai.agent.extraArgs" />
          </n-form-item>
          <n-form-item :label="t('settings.autoRefine')">
            <n-space
              vertical
              :size="2"
            >
              <n-switch
                v-model:value="form.ai.agent.autoRefine"
                data-test="auto-refine"
              />
              <n-text depth="3">
                {{ t('settings.autoRefineHint') }}
              </n-text>
            </n-space>
          </n-form-item>
        </n-form>
      </n-card>

      <n-card
        size="small"
        :title="t('settings.keys')"
      >
        <n-space
          align="center"
          :size="8"
        >
          <n-text>{{ t('settings.openai') }}</n-text>
          <n-input
            v-model:value="openaiKey"
            type="password"
            show-password-on="click"
            style="width: 320px"
            :placeholder="info.secrets.openai ? t('settings.keyStored') : t('settings.keyNone')"
            data-test="openai-key"
          />
          <n-button
            v-if="info.secrets.openai"
            size="small"
            @click="removeKey"
          >
            {{ t('settings.keyRemove') }}
          </n-button>
        </n-space>
        <n-text
          depth="3"
          style="display: block; margin-top: 6px"
        >
          {{ t('settings.keyNote') }}
        </n-text>
      </n-card>

      <n-space align="center">
        <n-button
          type="primary"
          :loading="saving"
          :disabled="!dirty"
          data-test="settings-save"
          @click="save"
        >
          {{ t('settings.save') }}
        </n-button>
        <n-button
          :disabled="!dirty"
          @click="info && take(info)"
        >
          {{ t('settings.revert') }}
        </n-button>
      </n-space>
      <n-alert
        v-if="message"
        :type="message.ok ? 'success' : 'error'"
        closable
        @close="message = null"
      >
        {{ message.text }}
      </n-alert>
    </n-space>
    <n-alert
      v-else-if="message"
      type="error"
    >
      {{ message.text }}
    </n-alert>
  </n-spin>
</template>
