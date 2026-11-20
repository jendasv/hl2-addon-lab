<script setup lang="ts">
/**
 * „Poly Haven materials“ (user 20 Nov): every deployed Poly Haven material measured against the reference
 * (woodfloor005a/008a: mean reflection ~0.03, fixed reflection map), largest area in the maps first. A row opens the
 * „deployed material“ window – also for materials without an F7 task.
 */
import { computed, h, onMounted, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { NAlert, NButton, NDataTable, NSpace, NTag, NText, type DataTableColumns } from 'naive-ui'
import { RpcError, call } from '../host/rpc'
import DeployedMaterialDialog from './DeployedMaterialDialog.vue'
import { stateType, type MaterialGloss } from './relief'

const { t, locale } = useI18n()
const rows = ref<MaterialGloss[]>([])
const loading = ref(false)
const error = ref<string | null>(null)
const show = ref(false)
const current = ref<MaterialGloss | null>(null)
/** Only materials that are not like the reference. */
const onlyOff = ref(false)

/** Largest area first (user 20 Nov) – the materials that matter most in the game are on top. */
const visible = computed(() =>
  (onlyOff.value ? rows.value.filter((r) => r.state !== 'Ok' && r.state !== 'Matte' && r.state !== 'Metal') : rows.value)
    .slice()
    .sort((a, b) => b.area - a.area || a.material.localeCompare(b.material)),
)
const areaFormat = computed(() => new Intl.NumberFormat(locale.value, { maximumFractionDigits: 0 }))

async function load(): Promise<void> {
  loading.value = true
  error.value = null
  try {
    rows.value = await call<MaterialGloss[]>('relief.list')
  } catch (e) {
    error.value = e instanceof RpcError ? `${t(`rpc.error.${e.code}`)} ${e.message}`.trim() : String(e)
  } finally {
    loading.value = false
  }
}

function openRow(r: MaterialGloss): void {
  current.value = r
  show.value = true
}

const columns = computed<DataTableColumns<MaterialGloss>>(() => [
  { title: t('mats.area'), key: 'area', align: 'right', render: (r) => areaFormat.value.format(r.area) },
  { title: t('mats.maps'), key: 'maps', align: 'right' },
  { title: t('mats.material'), key: 'material' },
  { title: t('mats.asset'), key: 'asset' },
  { title: t('mats.mask'), key: 'mask', render: (r) => r.deployed.maskMean.toFixed(3) },
  { title: t('mats.gloss'), key: 'tint', render: (r) => r.deployed.tint.toFixed(2) },
  { title: t('mats.strength'), key: 'strength', render: (r) => r.deployed.strength.toFixed(3) },
  {
    title: t('mats.reflect'),
    key: 'envmap',
    render: (r) => (r.deployed.envmap === null ? '' : r.deployed.envmap === 'env_cubemap' ? t('mats.reflectMap') : t('mats.reflectFixed')),
  },
  {
    title: t('mats.state'),
    key: 'state',
    render: (r) => h(NTag, { size: 'small', type: stateType(r.state) }, () => t(`dm.state.${r.state}`)),
  },
  { title: t('mats.task'), key: 'folder', render: (r) => (r.folder ? t('mats.hasTask') : '') },
])

onMounted(() => void load())
</script>

<template>
  <div
    class="mats"
    data-test="mats-page"
  >
    <n-space
      align="center"
      justify="space-between"
    >
      <n-text strong>
        {{ t('mats.title') }}
      </n-text>
      <n-space align="center">
        <n-button
          size="small"
          :type="onlyOff ? 'primary' : 'default'"
          data-test="mats-only-off"
          @click="onlyOff = !onlyOff"
        >
          {{ t('mats.onlyOff') }}
        </n-button>
        <n-button
          size="small"
          :loading="loading"
          data-test="mats-refresh"
          @click="load"
        >
          {{ t('mats.refresh') }}
        </n-button>
      </n-space>
    </n-space>
    <n-text
      depth="3"
      class="hint"
    >
      {{ t('mats.hint') }}
    </n-text>
    <n-alert
      v-if="error"
      type="error"
    >
      {{ error }}
    </n-alert>
    <n-data-table
      size="small"
      :columns="columns"
      :data="visible"
      :loading="loading"
      :row-key="(r: MaterialGloss) => r.material"
      :row-props="(r: MaterialGloss) => ({ style: 'cursor: pointer', 'data-test': 'mats-row', onClick: () => openRow(r) })"
      max-height="calc(100vh - 260px)"
    />
    <deployed-material-dialog
      v-model:show="show"
      :material="current?.material ?? null"
      :folder="current?.folder ?? null"
      @applied="load"
    />
  </div>
</template>

<style scoped>
.mats { display: flex; flex-direction: column; gap: 10px; padding: 16px; }
.hint { font-size: 12px; }
</style>
