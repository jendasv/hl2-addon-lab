<script setup lang="ts">
import { useFlashStore } from '../stores/flash'

/**
 * The global flash message (user 26 Nov): a box under the header, at most 30 % of the window wide, above every layer
 * (dialogs, drawers); slides in from the top, stays 3 s, slides back up. One line – a long text ends with "…" (the
 * whole text is in the tooltip and in the event log).
 */
defineProps<{ top: number }>()
const flash = useFlashStore()
</script>

<template>
  <teleport to="body">
    <transition name="al-flash">
      <div
        v-if="flash.current"
        :key="flash.current.id"
        class="al-flash"
        :class="`al-flash--${flash.current.kind}`"
        :style="{ top: `${top}px` }"
        role="status"
        aria-live="polite"
        :title="flash.current.text"
        data-test="flash"
        @click="flash.dismiss()"
      >
        {{ flash.current.text }}
      </div>
    </transition>
  </teleport>
</template>

<style>
.al-flash {
  position: fixed; left: 50%; transform: translateX(-50%); z-index: 10000;
  max-width: 30vw; min-width: 200px; box-sizing: border-box; padding: 10px 16px; border-radius: 6px;
  color: #fff; font-size: 14px; line-height: 20px; cursor: pointer;
  white-space: nowrap; overflow: hidden; text-overflow: ellipsis;
  box-shadow: 0 6px 18px rgba(0, 0, 0, 0.3);
}
.al-flash--success { background: #18a058; }
.al-flash--warning { background: #f0a020; color: #1f1f1f; }
.al-flash--error { background: #d03050; }
.al-flash-enter-active, .al-flash-leave-active { transition: transform 0.3s ease, opacity 0.3s ease; }
.al-flash-enter-from, .al-flash-leave-to { transform: translate(-50%, -150%); opacity: 0; }
</style>
