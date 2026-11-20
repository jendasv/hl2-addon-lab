<script setup lang="ts">
import { computed, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { NButton, NDropdown } from 'naive-ui'
import { isHosted, send } from '../host/bridge'
import { useHostStore } from '../stores/host'

/** Keep in sync with `AddonLab.Host/Contract/HostMessage.cs` (MessageTypes.AppQuit). */
const MSG_APP_QUIT = 'app.quit'

const props = defineProps<{ settingsOpen: boolean; materialsOpen?: boolean }>()
const emit = defineEmits<{ settings: []; materials: [] }>()

const { t } = useI18n()
const host = useHostStore()
const open = ref(false)
const hosted = isHosted()

/** Quitting during processing / deploy would cut the pipeline – only when nothing runs. */
const busy = computed(() => !!host.status?.busy)

const options = computed(() => [
  {
    key: 'materials',
    label: props.materialsOpen ? t('menu.closeMaterials') : t('mats.title'),
    disabled: !hosted,
  },
  {
    key: 'settings',
    label: props.settingsOpen ? t('menu.closeSettings') : t('settings.title'),
    disabled: !hosted,
  },
  { type: 'divider', key: 'd1' },
  {
    key: 'quit',
    label: busy.value ? t('menu.quitBusy') : t('menu.quit'),
    disabled: !hosted || busy.value,
  },
])

function select(key: string): void {
  open.value = false
  if (key === 'settings') emit('settings')
  else if (key === 'materials') emit('materials')
  else if (key === 'quit') send(MSG_APP_QUIT)
}
</script>

<template>
  <n-dropdown
    trigger="manual"
    placement="bottom-start"
    :show="open"
    :options="options"
    @select="select"
    @clickoutside="open = false"
  >
    <n-button
      quaternary
      size="small"
      class="burger-button"
      :aria-label="t('menu.label')"
      :aria-expanded="open"
      data-test="app-menu"
      @click="open = !open"
    >
      <span
        class="burger"
        :class="{ open }"
        aria-hidden="true"
      >
        <span />
        <span />
        <span />
      </span>
    </n-button>
  </n-dropdown>
</template>

<style scoped>
.burger-button { padding: 0 6px; }
/* three lines; open: the middle one fades out, the outer two turn into a cross */
.burger { position: relative; display: block; width: 20px; height: 14px; }
.burger span {
  position: absolute; left: 0; width: 100%; height: 2px; border-radius: 1px; background: currentColor;
  transition: transform 0.25s ease, opacity 0.2s ease, top 0.25s ease;
}
.burger span:nth-child(1) { top: 0; }
.burger span:nth-child(2) { top: 6px; }
.burger span:nth-child(3) { top: 12px; }
.burger.open span:nth-child(1) { top: 6px; transform: rotate(45deg); }
.burger.open span:nth-child(2) { opacity: 0; transform: scaleX(0.2); }
.burger.open span:nth-child(3) { top: 6px; transform: rotate(-45deg); }
@media (prefers-reduced-motion: reduce) { .burger span { transition: none; } }
</style>
