<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { NButton, NConfigProvider, NLayout, NLayoutContent, NLayoutHeader, NLayoutSider, NSpace, NTag, NText, darkTheme } from 'naive-ui'
import { useOsTheme } from 'naive-ui'
import AgentConsolePanel from './components/AgentConsolePanel.vue'
import { BAR_HEIGHT } from './components/agentConsole'
import EventsDrawer from './components/EventsDrawer.vue'
import GameLauncher from './components/GameLauncher.vue'
import InstallBar from './components/InstallBar.vue'
import LanguageSwitcher from './components/LanguageSwitcher.vue'
import SettingsPage from './components/SettingsPage.vue'
import StatusBar from './components/StatusBar.vue'
import LayerDetail from './components/LayerDetail.vue'
import TaskList from './components/TaskList.vue'
import { naiveLocaleFor } from './i18n'
import { isHosted } from './host/bridge'
import { useHostStore } from './stores/host'
import { useSettingsStore } from './stores/settings'
import { useTasksStore } from './stores/tasks'

const { t, locale } = useI18n()
const settings = useSettingsStore()
const osTheme = useOsTheme()

watch(
  () => settings.language,
  (code) => {
    locale.value = code
    document.documentElement.lang = code
    document.title = t('app.title')
  },
  { immediate: true },
)

const naive = computed(() => naiveLocaleFor(settings.language))
const theme = computed(() => (osTheme.value === 'dark' ? darkTheme : null))
const hosted = isHosted()
const tasks = useTasksStore()
const dark = computed(() => osTheme.value === 'dark')
// Native scrollbars (overflow: auto, also in teleported modals) and form controls follow the theme.
watch(
  dark,
  (isDark) => {
    document.documentElement.style.colorScheme = isDark ? 'dark' : 'light'
    document.documentElement.classList.toggle('al-dark-root', isDark)
  },
  { immediate: true },
)

const host = useHostStore()
const showEvents = ref(false)
const consoleHeight = ref(BAR_HEIGHT)
/** Right pane: layer detail or settings; picking a layer goes back to the detail. */
const page = ref<'detail' | 'settings'>('detail')
watch(
  () => tasks.selected,
  () => (page.value = 'detail'),
)

onMounted(() => {
  if (!hosted) return
  void tasks.load()
  void host.refreshStatus()
  void host.refreshOverview()
})
</script>

<template>
  <n-config-provider
    :theme="theme"
    :locale="naive.locale"
    :date-locale="naive.date"
  >
    <n-layout style="height: 100vh">
      <n-layout-header
        bordered
        style="padding: 10px 16px"
      >
        <n-space
          justify="space-between"
          align="center"
        >
          <n-space
            vertical
            :size="0"
          >
            <n-text
              strong
              data-test="app-title"
            >
              {{ t('app.title') }}
            </n-text>
            <n-text depth="3">
              {{ t('app.subtitle') }}
            </n-text>
          </n-space>
          <game-launcher v-if="hosted" />
          <n-space align="center">
            <status-bar
              v-if="hosted"
              @events="showEvents = true"
            />
            <n-tag
              size="small"
              :type="hosted ? 'success' : 'warning'"
            >
              {{ hosted ? t('host.connected') : t('host.browserMode') }}
            </n-tag>
            <language-switcher />
            <n-button
              size="small"
              :type="page === 'settings' ? 'primary' : 'default'"
              :disabled="!hosted"
              data-test="open-settings"
              @click="page = page === 'settings' ? 'detail' : 'settings'"
            >
              {{ t('settings.title') }}
            </n-button>
          </n-space>
        </n-space>
      </n-layout-header>
      <n-layout
        has-sider
        :style="{ height: `calc(100vh - 62px - ${consoleHeight}px)` }"
        :class="dark ? 'al-dark' : 'al-light'"
      >
        <n-layout-sider
          bordered
          :width="380"
          content-style="padding: 12px"
          :native-scrollbar="false"
        >
          <n-space
            justify="space-between"
            align="center"
            style="margin-bottom: 8px"
          >
            <n-text strong>
              {{ t('tasks.title') }}
            </n-text>
            <n-button
              size="tiny"
              :disabled="!hosted"
              @click="tasks.load()"
            >
              {{ t('tasks.refresh') }}
            </n-button>
          </n-space>
          <install-bar v-if="hosted" />
          <task-list />
        </n-layout-sider>
        <n-layout-content
          content-style="padding: 16px"
          :native-scrollbar="false"
        >
          <settings-page v-if="page === 'settings'" />
          <layer-detail v-else />
        </n-layout-content>
      </n-layout>
      <agent-console-panel
        v-if="hosted"
        v-model:height="consoleHeight"
        :dark="dark"
        :class="dark ? 'al-dark' : 'al-light'"
      />
    </n-layout>
    <events-drawer v-model:show="showEvents" />
  </n-config-provider>
</template>

<style>
.al-light { --al-border: #e0e0e6; --al-accent: #18a058; --al-selected: rgba(24, 160, 88, 0.08); }
.al-dark { --al-border: #3a3a40; --al-accent: #63e2b7; --al-selected: rgba(99, 226, 183, 0.1); }
/* native scrollbars styled like the Naive UI ones (thin, rounded) */
::-webkit-scrollbar { width: 8px; height: 8px; }
::-webkit-scrollbar-track, ::-webkit-scrollbar-corner { background: transparent; }
::-webkit-scrollbar-thumb { background: rgba(0, 0, 0, 0.25); border-radius: 4px; }
::-webkit-scrollbar-thumb:hover { background: rgba(0, 0, 0, 0.4); }
.al-dark-root body { background: #101014; }
.al-dark-root ::-webkit-scrollbar-thumb { background: rgba(255, 255, 255, 0.2); }
.al-dark-root ::-webkit-scrollbar-thumb:hover { background: rgba(255, 255, 255, 0.3); }
</style>
