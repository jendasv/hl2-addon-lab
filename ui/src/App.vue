<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { NButton, NConfigProvider, NLayout, NLayoutContent, NLayoutHeader, NLayoutSider, NSpace, NTag, NText, darkTheme } from 'naive-ui'
import { useOsTheme } from 'naive-ui'
import AppMenu from './components/AppMenu.vue'
import AgentConsolePanel from './components/AgentConsolePanel.vue'
import { BAR_HEIGHT } from './components/agentConsole'
import EventsDrawer from './components/EventsDrawer.vue'
import FlashMessage from './components/FlashMessage.vue'
import GameLauncher from './components/GameLauncher.vue'
import InstallBar from './components/InstallBar.vue'
import SettingsPage from './components/SettingsPage.vue'
import MaterialsPage from './components/MaterialsPage.vue'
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

function windowTitle(): string {
  return `${t('app.title')} – ${t('app.subtitle')}`
}

watch(
  () => settings.language,
  (code) => {
    locale.value = code
    document.documentElement.lang = code
    // the window title (next to the icon) follows the page title
    document.title = windowTitle()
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
/** Header: one row (menu, status, game); the layout below gets the rest of the window. */
const HEADER_HEIGHT = 52
const showEvents = ref(false)
const consoleHeight = ref(BAR_HEIGHT)
/** Right pane: layer detail or settings; picking a layer goes back to the detail. */
const page = ref<'detail' | 'settings' | 'materials'>('detail')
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
        :style="{ height: `${HEADER_HEIGHT}px`, padding: '0 16px', display: 'flex', alignItems: 'center' }"
      >
        <n-space
          justify="space-between"
          align="center"
          :wrap="false"
          style="width: 100%"
        >
          <n-space
            align="center"
            :wrap="false"
          >
            <app-menu
              :settings-open="page === 'settings'"
              :materials-open="page === 'materials'"
              @settings="page = page === 'settings' ? 'detail' : 'settings'"
              @materials="page = page === 'materials' ? 'detail' : 'materials'"
            />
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
          </n-space>
          <game-launcher v-if="hosted" />
        </n-space>
      </n-layout-header>
      <n-layout
        has-sider
        :style="{ height: `calc(100vh - ${HEADER_HEIGHT}px - ${consoleHeight}px)` }"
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
          <materials-page v-else-if="page === 'materials'" />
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
    <!-- results of actions: one global box under the header (user 26 Nov) -->
    <flash-message :top="HEADER_HEIGHT + 8" />
  </n-config-provider>
</template>

<style>
.al-light { --al-border: #e0e0e6; --al-accent: #18a058; --al-selected: rgba(24, 160, 88, 0.08); }
.al-dark { --al-border: #3a3a40; --al-accent: #63e2b7; --al-selected: rgba(99, 226, 183, 0.1); }
/* the same on the root – modals and popovers are teleported to <body>, outside the class above */
:root { --al-border: #e0e0e6; --al-accent: #18a058; --al-selected: rgba(24, 160, 88, 0.08); }
.al-dark-root { --al-border: #3a3a40; --al-accent: #63e2b7; --al-selected: rgba(99, 226, 183, 0.1); }
/* native scrollbars styled like the Naive UI ones (thin, rounded) */
::-webkit-scrollbar { width: 8px; height: 8px; }
::-webkit-scrollbar-track, ::-webkit-scrollbar-corner { background: transparent; }
::-webkit-scrollbar-thumb { background: rgba(0, 0, 0, 0.25); border-radius: 4px; }
::-webkit-scrollbar-thumb:hover { background: rgba(0, 0, 0, 0.4); }
.al-dark-root body { background: #101014; }
.al-dark-root ::-webkit-scrollbar-thumb { background: rgba(255, 255, 255, 0.2); }
.al-dark-root ::-webkit-scrollbar-thumb:hover { background: rgba(255, 255, 255, 0.3); }
</style>
