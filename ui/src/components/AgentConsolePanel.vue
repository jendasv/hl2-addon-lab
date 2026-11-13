<script setup lang="ts">
import { nextTick, onBeforeUnmount, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { NButton, NSpace, NTag, NText } from 'naive-ui'
import { Terminal } from '@xterm/xterm'
import { FitAddon } from '@xterm/addon-fit'
import '@xterm/xterm/css/xterm.css'
import { on } from '../host/bridge'
import { RpcError, call } from '../host/rpc'
import { BAR_HEIGHT, MSG_CONSOLE_EXIT, MSG_CONSOLE_OUTPUT } from './agentConsole'

const MIN_HEIGHT = 140
const HEIGHT_KEY = 'addonlab.console.height'

const props = defineProps<{ dark: boolean }>()
/** Total height of the panel in px (bar only when collapsed) – the layout above shrinks by it. */
const height = defineModel<number>('height', { required: true })

const { t } = useI18n()
const open = ref(false)
const state = ref<'idle' | 'running' | 'exited'>('idle')
const error = ref<string | null>(null)
const host = ref<HTMLElement | null>(null)
let term: Terminal | null = null
let fit: FitAddon | null = null
let observer: ResizeObserver | null = null

function storedHeight(): number {
  try {
    const v = Number(localStorage.getItem(HEIGHT_KEY))
    return Number.isFinite(v) && v >= MIN_HEIGHT ? v : 300
  } catch {
    return 300
  }
}

const bodyHeight = ref(storedHeight())

watch(
  [open, bodyHeight],
  () => {
    height.value = open.value ? BAR_HEIGHT + bodyHeight.value : BAR_HEIGHT
  },
  { immediate: true },
)

const theme = () =>
  props.dark
    ? { background: '#18181c', foreground: '#e0e0e6', cursor: '#63e2b7' }
    : { background: '#ffffff', foreground: '#1f2225', cursor: '#18a058', selectionBackground: '#c8e6d4' }

function errorText(e: unknown): string {
  return e instanceof RpcError ? `${t(`rpc.error.${e.code}`)} ${e.message}`.trim() : String(e)
}

async function start(): Promise<void> {
  if (!term) return
  error.value = null
  try {
    await call('console.start', { cols: term.cols, rows: term.rows })
    state.value = 'running'
  } catch (e) {
    error.value = errorText(e)
    state.value = 'idle'
  }
}

async function stop(): Promise<void> {
  await call('console.stop').catch(() => undefined)
  state.value = 'exited'
  term?.writeln(`\r\n${t('console.stopped')}`)
}

function ensureTerminal(): void {
  if (term || !host.value) return
  term = new Terminal({ fontFamily: 'Cascadia Mono, Consolas, monospace', fontSize: 13, cursorBlink: true, theme: theme() })
  fit = new FitAddon()
  term.loadAddon(fit)
  term.open(host.value)
  fit.fit()
  term.onData((data) => {
    if (state.value === 'running') void call('console.input', { data }).catch(() => undefined)
    else if (state.value === 'exited' && data === '\r') void restart()
  })
  term.onResize(({ cols, rows }) => {
    if (state.value === 'running') void call('console.resize', { cols, rows }).catch(() => undefined)
  })
  observer = new ResizeObserver(() => fit?.fit())
  observer.observe(host.value)
}

async function restart(): Promise<void> {
  term?.clear()
  await start()
}

async function toggle(): Promise<void> {
  open.value = !open.value
  if (!open.value) return
  await nextTick()
  ensureTerminal()
  fit?.fit()
  term?.focus()
  if (state.value === 'idle') await start()
}

// drag the top edge to resize; the height is remembered for this viewer
function startDrag(e: PointerEvent): void {
  const startY = e.clientY
  const startH = bodyHeight.value
  const move = (ev: PointerEvent) => {
    bodyHeight.value = Math.min(Math.max(MIN_HEIGHT, startH + (startY - ev.clientY)), window.innerHeight * 0.8)
  }
  const up = () => {
    window.removeEventListener('pointermove', move)
    window.removeEventListener('pointerup', up)
    try {
      localStorage.setItem(HEIGHT_KEY, String(Math.round(bodyHeight.value)))
    } catch {
      // storage unavailable: the height is just not remembered
    }
  }
  window.addEventListener('pointermove', move)
  window.addEventListener('pointerup', up)
}

const offOutput = on(MSG_CONSOLE_OUTPUT, (payload) => term?.write((payload as { data: string }).data))
const offExit = on(MSG_CONSOLE_EXIT, (payload) => {
  state.value = 'exited'
  term?.writeln(`\r\n${t('console.exited', { code: (payload as { code: number }).code })}`)
})

watch(
  () => props.dark,
  () => {
    if (term) term.options.theme = theme()
  },
)

onBeforeUnmount(() => {
  offOutput()
  offExit()
  observer?.disconnect()
  term?.dispose()
})
</script>

<template>
  <div
    class="console-panel"
    role="region"
    :aria-label="t('console.title')"
    :style="{ height: `${height}px` }"
    data-test="agent-console"
  >
    <div
      v-if="open"
      class="grip"
      @pointerdown.prevent="startDrag"
    />
    <div
      class="bar"
      :style="{ height: `${BAR_HEIGHT}px` }"
    >
      <n-space
        align="center"
        :size="8"
      >
        <n-button
          size="tiny"
          quaternary
          data-test="console-toggle"
          @click="toggle"
        >
          {{ open ? t('console.collapse') : t('console.expand') }}
        </n-button>
        <n-tag
          size="small"
          :type="state === 'running' ? 'success' : 'default'"
        >
          {{ t(`console.state.${state}`) }}
        </n-tag>
        <n-text
          v-if="error"
          type="error"
        >
          {{ error }}
        </n-text>
      </n-space>
      <n-space
        v-if="open"
        :size="6"
      >
        <n-button
          size="tiny"
          :disabled="state === 'running'"
          @click="restart"
        >
          {{ t('console.start') }}
        </n-button>
        <n-button
          size="tiny"
          :disabled="state !== 'running'"
          data-test="console-stop"
          @click="stop"
        >
          {{ t('console.stop') }}
        </n-button>
      </n-space>
    </div>
    <div
      v-show="open"
      ref="host"
      class="term"
      :style="{ height: `${bodyHeight}px` }"
    />
  </div>
</template>

<style scoped>
.console-panel { position: relative; border-top: 1px solid var(--al-border); display: flex; flex-direction: column; flex: none; }
.grip { position: absolute; top: -3px; left: 0; right: 0; height: 6px; cursor: ns-resize; z-index: 2; }
.bar { display: flex; align-items: center; justify-content: space-between; padding: 0 8px; flex: none; }
.term { padding: 4px 8px; box-sizing: border-box; overflow: hidden; }
</style>
