<script setup lang="ts">
/**
 * Running step of an install/deploy with its own timer (user 19 Nov): listens to `DeployStepStarted`, shows
 * "Step: … – m:ss" in yellow-orange while `active`; each new step resets the timer, gone when `active` ends.
 */
import { computed, onBeforeUnmount, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { onEvent } from '../host/events'
import { STEP_STARTED, elapsed, stepKey, stepMap } from './stepProgress'

const props = defineProps<{ active: boolean }>()
const { t } = useI18n()

const step = ref<{ script: string; args: string[]; since: number } | null>(null)
const now = ref(Date.now())
let timer: ReturnType<typeof setInterval> | undefined

const stop = onEvent(STEP_STARTED, (e) => {
  if (!props.active) return
  const script = typeof e.data?.script === 'string' ? e.data.script : '?'
  const args = Array.isArray(e.data?.args) ? e.data.args.map(String) : []
  step.value = { script, args, since: Date.now() }
  now.value = Date.now()
})

watch(
  () => props.active,
  (on) => {
    clearInterval(timer)
    timer = undefined
    step.value = null
    if (on) {
      timer = setInterval(() => (now.value = Date.now()), 1000)
    }
  },
  { immediate: true },
)

onBeforeUnmount(() => {
  stop()
  clearInterval(timer)
})

const text = computed(() =>
  step.value
    ? t('step.label', {
        step: t(`step.${stepKey(step.value.script, step.value.args)}`, { script: step.value.script, map: stepMap(step.value.args) }),
        time: elapsed(now.value - step.value.since),
      })
    : '',
)
</script>

<template>
  <div
    v-if="active && step"
    class="step"
    data-test="step-progress"
  >
    {{ text }}
  </div>
</template>

<style scoped>
.step {
  color: #f0a020;
  font-size: 13px;
  font-variant-numeric: tabular-nums;
}
</style>
