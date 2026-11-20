<script setup lang="ts">
/**
 * „Deployed material“ window (user 19 Nov): gloss, environment and gloss mask range of a deployed Poly Haven material,
 * and relief (normal map in light) per map – by default the map of the F7 sample, further maps as a checkbox list.
 * The relief variant is built once and reused; each new map costs one vrad run (~3 min).
 */
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { NAlert, NButton, NCheckbox, NCollapse, NCollapseItem, NModal, NRadioButton, NRadioGroup, NSlider, NSpace, NSpin, NTag, NText, useThemeVars } from 'naive-ui'
import { RpcError, call } from '../host/rpc'
import { useHostStore } from '../stores/host'
import { useTasksStore, type OperationResult } from '../stores/tasks'
import { GLOSS_MAX } from './polyHaven'
import { changedMaps, defaultSelection, estimate, maskCover, minutes, referenceTint, type ReliefInfo } from './relief'
import StepProgress from './StepProgress.vue'

const open = defineModel<boolean>('show', { required: true })

const { t } = useI18n()
// the modal is teleported out of the app root, where --al-border lives – take the border from the theme
const theme = useThemeVars()
const tasks = useTasksStore()
const host = useHostStore()
const info = ref<ReliefInfo | null>(null)
const loading = ref(false)
const applying = ref(false)
const result = ref<{ ok: boolean; text: string } | null>(null)
const gloss = ref(0)
const env = ref<'uvnitr' | 'venku'>('venku')
const range = ref<[number, number]>([0, 0.45])
const rangeTouched = ref(false)
const strength = ref(1)
const envLocal = ref(true)
const envLocalTouched = ref(false)
/** Answer of relief.cancel while the apply runs (cancelling / packing / idle). */
const cancelState = ref<string | null>(null)
const selected = ref<string[]>([])

const blocked = computed(() => !!tasks.running || !!host.status?.busy || !!host.status?.gameRunning)
const est = computed(() => (info.value ? estimate(info.value, selected.value) : { maps: 0, seconds: 0 }))
const changed = computed(() => (info.value ? changedMaps(info.value, selected.value) : []))
/** Live mask of the slider range (null until the roughness map is downloaded). */
const live = computed(() => {
  const m = info.value?.mask
  if (!m?.histogram.length) return null
  const c = maskCover(m.histogram, range.value[0], range.value[1])
  return { pct: Math.round(c.cover * 100), strength: (c.mean * gloss.value).toFixed(3) }
})

function errorText(e: unknown): string {
  return e instanceof RpcError ? `${t(`rpc.error.${e.code}`)} ${e.message}`.trim() : String(e)
}

async function load(): Promise<void> {
  const s = tasks.selected
  if (!s) return
  loading.value = true
  try {
    const i = await call<ReliefInfo>('relief.info', { folder: s.folder, material: s.material })
    info.value = i
    gloss.value = i.tint
    env.value = i.env
    range.value = [i.glossLow, i.glossHigh]
    strength.value = i.normalStrength
    envLocal.value = i.envLocal
    envLocalTouched.value = false
    rangeTouched.value = false
    selected.value = defaultSelection(i)
  } catch (e) {
    result.value = { ok: false, text: errorText(e) }
  } finally {
    loading.value = false
  }
}

watch(open, (v) => {
  if (!v) return
  result.value = null
  info.value = null
  void load()
})

function toggle(map: string, on: boolean): void {
  selected.value = on ? [...new Set([...selected.value, map])] : selected.value.filter((m) => m !== map)
}

function only(kind: 'sample' | 'all' | 'none'): void {
  const maps = info.value?.maps.filter((m) => !m.native) ?? []
  selected.value = kind === 'none' ? [] : kind === 'all' ? maps.map((m) => m.map) : maps.filter((m) => m.sample).map((m) => m.map)
}

async function cancel(): Promise<void> {
  try {
    const r = await call<{ state: string }>('relief.cancel')
    cancelState.value = r.state
  } catch (e) {
    result.value = { ok: false, text: errorText(e) }
  }
}

function useReference(): void {
  const m = info.value?.mask
  if (!m) return
  const tint = referenceTint(m.histogram, range.value[0], range.value[1], GLOSS_MAX)
  if (tint === null) return
  gloss.value = tint
  envLocal.value = false
  envLocalTouched.value = true
}

function useSubtle(): void {
  const m = info.value?.mask
  if (!m) return
  range.value = [m.subtleLow, m.subtleHigh]
  gloss.value = m.subtleTint
  rangeTouched.value = true
}

function useSuggested(): void {
  const m = info.value?.mask
  if (!m) return
  range.value = [m.suggestedLow, m.suggestedHigh]
  rangeTouched.value = true
}

async function apply(): Promise<void> {
  const s = tasks.selected
  if (!s || !info.value) return
  applying.value = true
  cancelState.value = null
  result.value = null
  try {
    const r = await call<OperationResult>('relief.apply', {
      folder: s.folder,
      material: s.material,
      maps: selected.value,
      tint: gloss.value,
      env: env.value,
      normalStrength: strength.value,
      ...(envLocalTouched.value ? { envLocal: envLocal.value } : {}),
      ...(rangeTouched.value ? { glossLow: range.value[0], glossHigh: range.value[1] } : {}),
    })
    cancelState.value = null
    result.value = { ok: r.status === 'Deployed', text: `${t(`install.status.${r.status}`, r.status)}: ${r.summary}` }
    await Promise.all([tasks.load(), tasks.loadDetail(), load()])
  } catch (e) {
    result.value = { ok: false, text: errorText(e) }
  } finally {
    applying.value = false
  }
}
</script>

<template>
  <n-modal
    v-model:show="open"
    preset="card"
    :title="t('dm.title', { material: info?.material ?? tasks.selected?.material ?? '' })"
    style="width: min(760px, 96vw)"
    data-test="dm-dialog"
  >
    <n-spin :show="loading">
      <div
        class="dm"
        :style="{ '--dm-border': theme.borderColor }"
      >
        <n-text
          v-if="loading && !info"
          depth="3"
        >
          {{ t('dm.loading') }}
        </n-text>
        <template v-if="info">
          <n-alert
            v-if="!info.supported"
            type="warning"
            data-test="dm-unsupported"
          >
            {{ t(`dm.reason.${info.reason}`) }}
          </n-alert>

          <section>
            <n-text strong>
              {{ t('dm.look') }}
            </n-text>
            <n-space align="center">
              <n-text>{{ t('ph.env') }}</n-text>
              <n-radio-group
                v-model:value="env"
                size="small"
                data-test="dm-env"
              >
                <n-radio-button value="uvnitr">
                  {{ t('ph.inside') }}
                </n-radio-button>
                <n-radio-button value="venku">
                  {{ t('ph.outside') }}
                </n-radio-button>
              </n-radio-group>
              <n-checkbox
                :checked="!envLocal"
                data-test="dm-fixed-cube"
                @update:checked="(v: boolean) => { envLocal = !v; envLocalTouched = true }"
              >
                {{ t('dm.fixedCube') }}
              </n-checkbox>
            </n-space>
            <n-space
              align="center"
              :wrap="false"
            >
              <n-text>{{ t('ph.gloss') }}</n-text>
              <n-slider
                v-model:value="gloss"
                :min="0"
                :max="GLOSS_MAX"
                :step="0.01"
                style="width: 260px"
                data-test="dm-gloss"
              />
              <n-text strong>
                {{ gloss === 0 ? t('ph.glossMatte') : gloss.toFixed(2) }}
              </n-text>
            </n-space>
            <n-space
              align="center"
              :wrap="false"
            >
              <n-text>{{ t('dm.maskRange') }}</n-text>
              <n-slider
                v-model:value="range"
                range
                :min="0"
                :max="1"
                :step="0.01"
                style="width: 260px"
                data-test="dm-range"
                @update:value="rangeTouched = true"
              />
              <n-text>{{ t('dm.rangeValue', { low: range[0].toFixed(2), high: range[1].toFixed(2) }) }}</n-text>
            </n-space>
            <n-space
              v-if="info.mask"
              align="center"
            >
              <n-text
                :type="live && live.pct > 60 ? 'warning' : 'default'"
                data-test="dm-live"
              >
                {{ live ? t('dm.maskLive', live) : '' }}
              </n-text>
              <n-button
                size="tiny"
                type="primary"
                data-test="dm-reference"
                @click="useReference"
              >
                {{ t('dm.reference') }}
              </n-button>
              <n-button
                size="tiny"
                data-test="dm-subtle"
                @click="useSubtle"
              >
                {{ t('dm.subtle') }}
              </n-button>
            </n-space>
            <n-text
              v-if="info.mask"
              depth="3"
              class="hint"
            >
              {{ t('dm.maskInfo', { pct: Math.round(info.mask.cover * 100), low: info.mask.smoothLow.toFixed(2), high: info.mask.smoothHigh.toFixed(2) }) }}
            </n-text>
            <n-text
              v-else
              depth="3"
              class="hint"
            >
              {{ t('dm.maskUnknown') }}
            </n-text>
            <n-alert
              v-if="info.mask?.dead && !rangeTouched"
              type="warning"
              data-test="dm-mask-dead"
            >
              {{ t('dm.maskDead', { low: info.mask.suggestedLow.toFixed(2), high: info.mask.suggestedHigh.toFixed(2) }) }}
              <n-button
                size="tiny"
                style="margin-left: 8px"
                data-test="dm-mask-suggested"
                @click="useSuggested"
              >
                {{ t('dm.maskUseSuggested') }}
              </n-button>
            </n-alert>
            <n-collapse data-test="dm-help">
              <n-collapse-item
                :title="t('dm.help.title')"
                name="help"
              >
                <div class="help">
                  <p>{{ t('dm.help.gloss') }}</p>
                  <p>{{ t('dm.help.range') }}</p>
                  <p>{{ t('dm.help.reference') }}</p>
                  <p>{{ t('dm.help.subtle') }}</p>
                  <p>{{ t('dm.help.env') }}</p>
                  <p>{{ t('dm.help.limit') }}</p>
                </div>
              </n-collapse-item>
            </n-collapse>
          </section>

          <section>
            <n-text strong>
              {{ t('dm.relief') }}
            </n-text>
            <n-space
              align="center"
              :wrap="false"
            >
              <n-text>{{ t('dm.strength') }}</n-text>
              <n-slider
                v-model:value="strength"
                :min="0.5"
                :max="4"
                :step="0.25"
                style="width: 260px"
                data-test="dm-strength"
              />
              <n-text strong>
                {{ strength.toFixed(2) }}
              </n-text>
            </n-space>
            <n-text
              depth="3"
              class="hint"
            >
              {{ t('dm.strengthHint') }}
            </n-text>
            <n-text
              depth="3"
              class="hint"
            >
              {{ t('dm.reliefHint', { variant: info.variant ?? '-' }) }}
            </n-text>
            <n-space size="small">
              <n-button
                size="tiny"
                data-test="dm-only-sample"
                @click="only('sample')"
              >
                {{ t('dm.onlySample') }}
              </n-button>
              <n-button
                size="tiny"
                @click="only('all')"
              >
                {{ t('dm.all') }}
              </n-button>
              <n-button
                size="tiny"
                @click="only('none')"
              >
                {{ t('dm.none') }}
              </n-button>
            </n-space>
            <div class="maps">
              <div
                v-for="m in info.maps"
                :key="m.map"
                class="map"
                data-test="dm-map"
              >
                <n-checkbox
                  :checked="selected.includes(m.map)"
                  :disabled="m.native"
                  :data-map="m.map"
                  @update:checked="(v: boolean) => toggle(m.map, v)"
                >
                  {{ m.map }}
                </n-checkbox>
                <n-text depth="3">
                  {{ t('dm.faces', { n: m.faces }) }}
                </n-text>
                <n-tag
                  v-if="m.sample"
                  size="tiny"
                  type="info"
                >
                  {{ t('dm.sample') }}
                </n-tag>
                <n-tag
                  v-if="m.native"
                  size="tiny"
                >
                  {{ t('dm.native') }}
                </n-tag>
                <n-tag
                  v-else-if="m.built"
                  size="tiny"
                  type="success"
                >
                  {{ t('dm.built') }}
                </n-tag>
              </div>
            </div>
            <n-text
              depth="3"
              data-test="dm-estimate"
            >
              {{ est.maps ? t('dm.estimate', { maps: est.maps, min: minutes(est.seconds) }) : t('dm.noVrad') }}
              {{ changed.length ? t('dm.changed', { n: changed.length }) : '' }}
            </n-text>
          </section>
        </template>

        <n-space align="center">
          <n-button
            type="primary"
            :disabled="!info?.supported || blocked"
            :loading="applying"
            data-test="dm-apply"
            @click="apply"
          >
            {{ t('dm.apply') }}
          </n-button>
          <n-button
            v-if="applying"
            type="warning"
            :disabled="cancelState === 'cancelling'"
            data-test="dm-cancel"
            @click="cancel"
          >
            {{ t('dm.cancel') }}
          </n-button>
          <n-button @click="open = false">
            {{ t('ph.close') }}
          </n-button>
          <n-text
            v-if="applying && cancelState"
            :type="cancelState === 'packing' ? 'warning' : 'default'"
            data-test="dm-cancel-state"
          >
            {{ cancelState === 'packing' ? t('dm.cancelPacking') : cancelState === 'idle' ? t('dm.cancelIdle') : t('dm.cancelling') }}
          </n-text>
          <n-text
            v-if="host.status?.gameRunning"
            type="warning"
          >
            {{ t('detail.gameRunning') }}
          </n-text>
        </n-space>
        <step-progress :active="applying" />
        <n-alert
          v-if="result"
          :type="result.ok ? 'success' : 'error'"
          closable
          @close="result = null"
        >
          {{ result.text }}
        </n-alert>
      </div>
    </n-spin>
  </n-modal>
</template>

<style scoped>
.dm { display: flex; flex-direction: column; gap: 14px; min-height: 200px; }
section { display: flex; flex-direction: column; gap: 8px; padding: 10px 12px; border: 1px solid var(--dm-border); border-radius: 8px; }
.hint { display: block; font-size: 12px; }
.maps { display: flex; flex-direction: column; gap: 2px; max-height: 260px; overflow: auto; padding: 4px; border: 1px solid var(--dm-border); border-radius: 6px; }
.map { display: flex; gap: 10px; align-items: center; }
.help { font-size: 12px; line-height: 1.45; font-style: italic; padding: 8px 10px; border-radius: 6px; background: rgba(0, 0, 0, 0.18); }
.help p:last-child { margin-bottom: 0; }
.help p { margin: 0 0 6px; }
</style>
