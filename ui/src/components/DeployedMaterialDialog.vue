<script setup lang="ts">
/**
 * „Deployed material“ window (user 19–20 Nov): reflections, gloss and relief of a deployed Poly Haven material in three
 * blocks. The approved reference (woodfloor005a/008a, d2_coast_07): mean reflection ~0.03 with the fixed reflection map.
 * Opens for the selected layer (F7 task) or for any material from the „Poly Haven materials“ list (props).
 */
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { NAlert, NButton, NCheckbox, NCollapse, NCollapseItem, NModal, NRadioButton, NRadioGroup, NSlider, NSpace, NSpin, NTag, NText, useThemeVars } from 'naive-ui'
import { RpcError, call } from '../host/rpc'
import { useHostStore } from '../stores/host'
import { useTasksStore, type OperationResult } from '../stores/tasks'
import { GLOSS_MAX } from './polyHaven'
import { changedMaps, defaultSelection, estimate, maskCover, minutes, referenceTint, reflectOf, stateType, type ReflectSource, type ReliefInfo } from './relief'
import StepProgress from './StepProgress.vue'

const open = defineModel<boolean>('show', { required: true })
/** Material from the „Poly Haven materials“ list; without it the selected layer. */
const props = defineProps<{ material?: string | null; folder?: string | null }>()
const emit = defineEmits<{ applied: [] }>()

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
const reflect = ref<ReflectSource>('venku')
const range = ref<[number, number]>([0, 0.45])
const rangeTouched = ref(false)
const strength = ref(1)
const glossAo = ref(false)
/** Answer of relief.cancel while the apply runs (cancelling / packing / idle). */
const cancelState = ref<string | null>(null)
const selected = ref<string[]>([])

const target = computed(() => {
  if (props.material) return { material: props.material, ...(props.folder ? { folder: props.folder } : {}) }
  const s = tasks.selected
  return s ? { material: s.material, folder: s.folder } : null
})
const blocked = computed(() => !!tasks.running || !!host.status?.busy || !!host.status?.gameRunning)
const est = computed(() => (info.value ? estimate(info.value, selected.value) : { maps: 0, seconds: 0 }))
const changed = computed(() => (info.value ? changedMaps(info.value, selected.value) : []))
const nativeMaps = computed(() => info.value?.maps.filter((m) => m.native) ?? [])
const reliefMaps = computed(() => info.value?.maps.filter((m) => !m.native) ?? [])
/** The relief strength does something: the original has a normal map, or some maps get the relief variant. */
const strengthActive = computed(() => nativeMaps.value.length > 0 || selected.value.length > 0)
/** Estimate of the slider range (null until the roughness map is downloaded). */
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
  const tg = target.value
  if (!tg) return
  loading.value = true
  try {
    const i = await call<ReliefInfo>('relief.info', tg)
    info.value = i
    gloss.value = i.tint
    reflect.value = reflectOf(i)
    range.value = [i.glossLow, i.glossHigh]
    strength.value = i.normalStrength
    glossAo.value = i.glossAo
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
  const maps = reliefMaps.value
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

/** Reference: gloss for a mean reflection of 0.03 in the current range, fixed reflection map. */
function useReference(): void {
  const i = info.value
  if (!i?.mask) return
  const tint = referenceTint(i.mask.histogram, range.value[0], range.value[1], GLOSS_MAX)
  if (tint === null) return
  gloss.value = tint
  if (reflect.value === 'mapa') reflect.value = i.env
}

function useSuggested(): void {
  const m = info.value?.mask
  if (!m) return
  range.value = [m.suggestedLow, m.suggestedHigh]
  rangeTouched.value = true
}

async function apply(): Promise<void> {
  const tg = target.value
  const i = info.value
  if (!tg || !i) return
  applying.value = true
  cancelState.value = null
  result.value = null
  try {
    const r = await call<OperationResult>('relief.apply', {
      ...tg,
      maps: selected.value,
      tint: gloss.value,
      env: reflect.value === 'mapa' ? i.env : reflect.value,
      normalStrength: strength.value,
      glossAo: glossAo.value,
      ...(i.originalEnvmap ? { envLocal: reflect.value === 'mapa' } : {}),
      ...(rangeTouched.value ? { glossLow: range.value[0], glossHigh: range.value[1] } : {}),
    })
    cancelState.value = null
    result.value = { ok: r.status === 'Deployed', text: `${t(`install.status.${r.status}`, r.status)}: ${r.summary}` }
    emit('applied')
    await Promise.all([i.hasTask ? tasks.load() : null, i.hasTask ? tasks.loadDetail() : null, load()])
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
    :title="t('dm.title', { material: info?.material ?? target?.material ?? '' })"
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
          <n-space
            v-if="info.deployed"
            align="center"
            data-test="dm-deployed"
          >
            <n-text>
              {{ t('dm.deployed', { mask: info.deployed.maskMean.toFixed(3), tint: info.deployed.tint.toFixed(2), strength: info.deployed.strength.toFixed(3) }) }}
            </n-text>
            <n-tag
              v-if="info.state"
              size="small"
              :type="stateType(info.state)"
              data-test="dm-state"
            >
              {{ t(`dm.state.${info.state}`) }}
            </n-tag>
          </n-space>

          <section data-test="dm-reflect-block">
            <n-text strong>
              {{ t('dm.reflect') }}
            </n-text>
            <n-radio-group
              v-model:value="reflect"
              size="small"
              data-test="dm-reflect"
            >
              <n-radio-button value="uvnitr">
                {{ t('dm.reflectInside') }}
              </n-radio-button>
              <n-radio-button value="venku">
                {{ t('dm.reflectOutside') }}
              </n-radio-button>
              <n-radio-button
                value="mapa"
                :disabled="!info.originalEnvmap"
              >
                {{ t('dm.reflectMap') }}
              </n-radio-button>
            </n-radio-group>
            <n-text
              depth="3"
              class="hint"
            >
              {{ reflect === 'mapa' ? t('dm.reflectMapHint') : info.originalEnvmap ? t('dm.reflectFixedHint') : t('dm.reflectNoMap') }}
            </n-text>
          </section>

          <section data-test="dm-gloss-block">
            <n-text strong>
              {{ t('dm.glossTitle') }}
            </n-text>
            <n-space align="center">
              <n-button
                size="small"
                type="primary"
                :disabled="!info.mask"
                data-test="dm-reference"
                @click="useReference"
              >
                {{ t('dm.reference') }}
              </n-button>
              <n-text
                depth="3"
                class="hint"
              >
                {{ t('dm.referenceHint') }}
              </n-text>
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
            <n-checkbox
              v-model:checked="glossAo"
              data-test="dm-ao"
            >
              {{ t('dm.glossAo') }}
            </n-checkbox>
            <n-text
              v-if="live"
              :type="live.pct > 60 ? 'warning' : 'default'"
              data-test="dm-live"
            >
              {{ t('dm.maskLive', live) }}{{ glossAo ? ' ' + t('dm.maskLiveAo') : '' }}
            </n-text>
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
                  <p>{{ t('dm.help.reference') }}</p>
                  <p>{{ t('dm.help.gloss') }}</p>
                  <p>{{ t('dm.help.range') }}</p>
                  <p>{{ t('dm.help.ao') }}</p>
                  <p>{{ t('dm.help.reflect') }}</p>
                  <p>{{ t('dm.help.limit') }}</p>
                </div>
              </n-collapse-item>
            </n-collapse>
          </section>

          <section data-test="dm-relief-block">
            <n-text strong>
              {{ t('dm.relief') }}
            </n-text>
            <n-space
              align="center"
              :wrap="false"
            >
              <n-text :depth="strengthActive ? 1 : 3">
                {{ t('dm.strength') }}
              </n-text>
              <n-slider
                v-model:value="strength"
                :min="0.5"
                :max="4"
                :step="0.25"
                :disabled="!strengthActive"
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
              {{ strengthActive ? t('dm.strengthHint') : t('dm.strengthInactive') }}
            </n-text>
            <n-text
              v-if="nativeMaps.length"
              class="hint"
              data-test="dm-native"
            >
              {{ t('dm.reliefNative', { n: nativeMaps.length }) }}
            </n-text>
            <template v-if="reliefMaps.length">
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
                  v-for="m in reliefMaps"
                  :key="m.map"
                  class="map"
                  data-test="dm-map"
                >
                  <n-checkbox
                    :checked="selected.includes(m.map)"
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
                    v-if="m.built"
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
            </template>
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
