<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { NButton, NDropdown, NSpace, NTag, NText } from 'naive-ui'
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
const error = ref<string | null>(null)

const label = (g: GameOption) => t(`game.name.${g.id}`) + (g.addons ? ` ${t('game.withAddons')}` : '')
const options = computed(() =>
  games.value.map((g) => ({ key: g.id, label: label(g), disabled: !g.available })),
)
const current = computed(() => games.value.find((g) => g.id === selected.value) ?? null)
const running = computed(() => !!host.status?.gameRunning)

// whether the game runs is shown here, right before the game choice (moved from the status bar 18 Nov)

function choose(id: string): void {
  selected.value = id
  error.value = null
  try {
    localStorage.setItem(SELECTED_KEY, id)
  } catch {
    // storage unavailable: the choice is just not remembered
  }
}

async function launch(): Promise<void> {
  if (!current.value) return
  launching.value = true
  error.value = null
  try {
    await call('game.launch', { id: current.value.id })
  } catch (e) {
    error.value = e instanceof RpcError ? `${t(`rpc.error.${e.code}`)} ${e.message}`.trim() : String(e)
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
    <n-text
      v-if="error"
      type="error"
    >
      {{ error }}
    </n-text>
    <n-tag
      v-if="host.status"
      size="small"
      :type="running ? 'warning' : 'default'"
      data-test="status-game"
    >
      {{ running ? t('status.gameRunning') : t('status.gameClosed') }}
    </n-tag>
    <n-dropdown
      trigger="click"
      :options="options"
      @select="choose"
    >
      <n-button
        size="small"
        data-test="game-menu"
      >
        <span data-test="game-selected">{{ current ? t('game.menu', { name: label(current) }) : t('game.none') }}</span>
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
  </n-space>
</template>
