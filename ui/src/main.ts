import { createApp } from 'vue'
import { createPinia } from 'pinia'
import App from './App.vue'
import { createAppI18n } from './i18n'
import { send } from './host/bridge'

/** Keep in sync with `AddonLab.Host/Contract/HostMessage.cs` (MessageTypes.UiReady). */
const MSG_UI_READY = 'ui.ready'

// A file dropped outside a drop zone must not make WebView2 navigate to it.
window.addEventListener('dragover', (e) => e.preventDefault())
window.addEventListener('drop', (e) => e.preventDefault())

createApp(App).use(createPinia()).use(createAppI18n()).mount('#app')

// The host answers with the stored language (settings.language).
send(MSG_UI_READY)
