<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { NButton, NDropdown, NSpace, NText } from 'naive-ui'
import { RpcError, call } from '../host/rpc'
import { useHostStore } from '../stores/host'

/** Mirrors `AddonLab.Host.Ui.GameOption`. */
interface GameOption {
  id: string
  folder: string
  path: string
  available: boolean
  /** This project's addons are deployed into this game (HL2MMod_HL2). */
  addons: boolean
}

const SELECTED_KEY = 'addonlab.game.selected'

const { t } = useI18n()
const host = useHostStore()
const games = ref<GameOption[]>([])
const selected = ref<string | null>(null)
const launching = ref(false)
const message = ref<{ ok: boolean; text: string } | null>(null)

const label = (g: GameOption) => t(`game.name.${g.id}`) + (g.addons ? ` ${t('game.withAddons')}` : '')
const options = computed(() =>
  games.value.map((g) => ({ key: g.id, label: label(g), disabled: !g.available })),
)
const current = computed(() => games.value.find((g) => g.id === selected.value) ?? null)
const running = computed(() => !!host.status?.gameRunning)

// the launch note follows the game: "running" once it is detected, gone when it is closed
watch(running, (now) => {
  if (now && message.value?.ok) message.value = { ok: true, text: t('game.running') }
  else if (!now) message.value = null
})

function choose(id: string): void {
  selected.value = id
  message.value = null
  try {
    localStorage.setItem(SELECTED_KEY, id)
  } catch {
    // storage unavailable: the choice is just not remembered
  }
}

async function launch(): Promise<void> {
  if (!current.value) return
  launching.value = true
  message.value = null
  try {
    await call('game.launch', { id: current.value.id })
    message.value = { ok: true, text: t('game.started') }
  } catch (e) {
    message.value = { ok: false, text: e instanceof RpcError ? `${t(`rpc.error.${e.code}`)} ${e.message}`.trim() : String(e) }
  } finally {
    launching.value = false
  }
}

onMounted(async () => {
  try {
    games.value = await call<GameOption[]>('game.options')
  } catch {
    games.value = []
  }
  let stored: string | null = null
  try {
    stored = localStorage.getItem(SELECTED_KEY)
  } catch {
    stored = null
  }
  const first = games.value.find((g) => g.available)
  selected.value = games.value.some((g) => g.id === stored && g.available) ? stored : (first?.id ?? null)
})
</script>

<template>
  <n-space
    align="center"
    :size="6"
    data-test="game-launcher"
  >
    <n-dropdown
      trigger="click"
      :options="options"
      @select="choose"
    >
      <n-button
        size="small"
        data-test="game-menu"
      >
        {{ t('game.menu') }}
      </n-button>
    </n-dropdown>
    <n-button
      size="small"
      type="primary"
      :disabled="!current || running"
      :loading="launching"
      :title="running ? t('game.alreadyRunning') : undefined"
      data-test="game-launch"
      @click="launch"
    >
      {{ t('game.launch') }}
    </n-button>
    <n-text
      v-if="current"
      data-test="game-selected"
    >
      {{ label(current) }}
    </n-text>
    <n-text
      v-else
      depth="3"
    >
      {{ t('game.none') }}
    </n-text>
    <n-text
      v-if="message"
      :type="message.ok ? 'success' : 'error'"
    >
      {{ message.text }}
    </n-text>
  </n-space>
</template>
