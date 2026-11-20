<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { NAlert, NButton, NCheckbox, NEmpty, NInput, NModal, NPopconfirm, NRadioButton, NRadioGroup, NSlider, NSpace, NSpin, NTag, NText } from 'naive-ui'
import { RpcError, call } from '../host/rpc'
import { useHostStore } from '../stores/host'
import { useTasksStore, type OperationResult } from '../stores/tasks'
import { GLOSS_MAX, initialGloss, phTileSize, sortAssets, type PhAsset, type PhSearch, type PhSort } from './polyHaven'
import StepProgress from './StepProgress.vue'
import DeployedMaterialDialog from './DeployedMaterialDialog.vue'

const open = defineModel<boolean>('show', { required: true })

const { t } = useI18n()
const tasks = useTasksStore()
const host = useHostStore()
const search = ref<PhSearch | null>(null)
const query = ref('')
const loading = ref(false)
const selected = ref<PhAsset | null>(null)
const rotate = ref(false)
const env = ref<'uvnitr' | 'venku'>('uvnitr')
const applying = ref(false)
const reverting = ref(false)
const glossing = ref(false)
const gloss = ref(0)
const showDeployed = ref(false)
const result = ref<{ ok: boolean; text: string } | null>(null)
const sort = ref<PhSort>('size')
/** Search results in the chosen order (default: largest real size first). */
const assets = computed(() => sortAssets(search.value?.assets ?? [], sort.value))

/** Preview box edge in px; both boxes show the same piece of the world: 3×3 game tiles. */
const BOX = 300

const hl2 = computed(() => tasks.detail?.images?.hl2 ?? tasks.detail?.images?.game ?? null)
const phTile = computed(() => (selected.value && search.value ? phTileSize(BOX, search.value.tileM, selected.value.sizeM) : 0))
const smallPattern = computed(() => !!selected.value && !!search.value && selected.value.sizeM < search.value.tileM / 2)
/** The deployed material is shown and only its gloss differs → offer the quick gloss change. */
const glossChanged = computed(
  () =>
    !!search.value?.current &&
    search.value.gloss.current !== null &&
    selected.value?.id === search.value.current &&
    Math.abs(gloss.value - search.value.gloss.current) > 0.004,
)
const blocked = computed(() => !!tasks.running || !!host.status?.busy || !!host.status?.gameRunning)

function errorText(e: unknown): string {
  return e instanceof RpcError ? `${t(`rpc.error.${e.code}`)} ${e.message}`.trim() : String(e)
}

let timer: ReturnType<typeof setTimeout> | undefined
async function load(): Promise<void> {
  const s = tasks.selected
  if (!s) return
  loading.value = true
  try {
    search.value = await call<PhSearch>('polyhaven.search', { folder: s.folder, material: s.material, query: query.value.trim() || null })
    if (selected.value && !search.value.assets.some((a) => a.id === selected.value!.id)) selected.value = null
    selected.value ??= search.value.assets.find((a) => a.id === search.value!.current) ?? assets.value[0] ?? null
    gloss.value = initialGloss(search.value.gloss)
  } catch (e) {
    result.value = { ok: false, text: errorText(e) }
  } finally {
    loading.value = false
  }
}

watch(open, (v) => {
  if (!v) return
  result.value = null
  query.value = ''
  selected.value = null
  search.value = null
  void load()
})
watch(query, () => {
  clearTimeout(timer)
  timer = setTimeout(() => void load(), 350)
})

async function revert(): Promise<void> {
  const s = tasks.selected
  if (!s) return
  reverting.value = true
  result.value = null
  try {
    const r = await call<OperationResult>('polyhaven.revert', { folder: s.folder, material: s.material })
    result.value = { ok: r.status === 'Deployed', text: `${t(`install.status.${r.status}`, r.status)}: ${r.summary}` }
    await Promise.all([tasks.load(), tasks.loadDetail(), load()])
  } catch (e) {
    result.value = { ok: false, text: errorText(e) }
  } finally {
    reverting.value = false
  }
}

async function changeGloss(): Promise<void> {
  const s = tasks.selected
  if (!s) return
  glossing.value = true
  result.value = null
  try {
    const r = await call<OperationResult>('polyhaven.gloss', { folder: s.folder, material: s.material, tint: gloss.value })
    result.value = { ok: r.status === 'Deployed', text: `${t(`install.status.${r.status}`, r.status)}: ${r.summary}` }
    await Promise.all([tasks.load(), tasks.loadDetail(), load()])
  } catch (e) {
    result.value = { ok: false, text: errorText(e) }
  } finally {
    glossing.value = false
  }
}

async function apply(): Promise<void> {
  const s = tasks.selected
  if (!s || !selected.value) return
  applying.value = true
  result.value = null
  try {
    const r = await call<OperationResult>('polyhaven.apply', {
      folder: s.folder,
      material: s.material,
      asset: selected.value.id,
      rotate: rotate.value,
      env: env.value,
      tint: gloss.value,
    })
    result.value = { ok: r.status === 'Deployed', text: `${t(`install.status.${r.status}`, r.status)}: ${r.summary}` }
    await Promise.all([tasks.load(), tasks.loadDetail(), load()])
  } catch (e) {
    result.value = { ok: false, text: errorText(e) }
  } finally {
    applying.value = false
  }
}
</script>

<template>
  <n-modal
    v-model:show="open"
    preset="card"
    :title="t('ph.title', { material: tasks.selected?.material ?? '' })"
    style="width: min(1180px, 96vw)"
    data-test="ph-dialog"
  >
    <div class="ph">
      <div class="left">
        <n-input
          v-model:value="query"
          size="small"
          clearable
          :placeholder="t('ph.search')"
          data-test="ph-query"
        />
        <n-text
          v-if="search"
          depth="3"
          class="kind"
        >
          {{ t('ph.kind', { family: search.family, where: search.floor ? t('ph.floor') : t('ph.wall'), profile: search.profile }) }}
        </n-text>
        <n-space
          align="center"
          size="small"
        >
          <n-text
            depth="3"
            class="kind"
          >
            {{ t('ph.sort') }}
          </n-text>
          <n-radio-group
            v-model:value="sort"
            size="small"
            data-test="ph-sort"
          >
            <n-radio-button value="size">
              {{ t('ph.sortSize') }}
            </n-radio-button>
            <n-radio-button value="match">
              {{ t('ph.sortMatch') }}
            </n-radio-button>
          </n-radio-group>
        </n-space>
        <n-spin :show="loading">
          <n-empty
            v-if="search && !search.assets.length"
            :description="search.catalog ? t('ph.none') : t('ph.noCatalog')"
          />
          <div class="grid">
            <button
              v-for="a in assets"
              :key="a.id"
              type="button"
              class="cand"
              :class="{ sel: selected?.id === a.id }"
              :title="a.tags.join(', ')"
              data-test="ph-candidate"
              @click="selected = a"
            >
              <img
                :src="a.thumb"
                :alt="a.name"
                loading="lazy"
              >
              <span class="name">{{ a.name }}</span>
              <span class="size">{{ t('ph.size', { m: a.sizeM.toFixed(1) }) }}</span>
              <n-tag
                v-if="a.id === search?.current"
                size="tiny"
                type="success"
              >
                {{ t('ph.deployed') }}
              </n-tag>
            </button>
          </div>
        </n-spin>
      </div>

      <div class="right">
        <n-alert
          v-if="search && !search.supported"
          type="warning"
          data-test="ph-unsupported"
        >
          {{ t('ph.unsupported') }}
        </n-alert>
        <n-space
          :size="12"
          :wrap="false"
        >
          <figure>
            <div
              class="box"
              :style="{ width: `${BOX}px`, height: `${BOX}px`, backgroundImage: hl2 ? `url('${hl2}')` : 'none', backgroundSize: `${BOX / 3}px` }"
            />
            <figcaption>{{ t('ph.hl2') }}</figcaption>
          </figure>
          <figure>
            <div
              class="box clip"
              :style="{ width: `${BOX}px`, height: `${BOX}px` }"
            >
              <div
                v-if="selected"
                class="box"
                data-test="ph-preview"
                :style="{
                  width: `${BOX}px`,
                  height: `${BOX}px`,
                  backgroundImage: `url('${selected.diffuse}')`,
                  backgroundSize: `${phTile}px`,
                  transform: rotate ? 'rotate(90deg)' : 'none',
                }"
              />
            </div>
            <figcaption>{{ selected ? selected.name : t('ph.pick') }}</figcaption>
          </figure>
        </n-space>
        <n-text
          v-if="search"
          depth="3"
        >
          {{ t('ph.scale', { tile: search.tileM.toFixed(2), span: (search.tileM * 3).toFixed(1) }) }}{{ search.tileEstimated ? ` ${t('ph.estimated')}` : '' }}
        </n-text>
        <n-alert
          v-if="smallPattern"
          type="warning"
        >
          {{ t('ph.small', { size: selected!.sizeM.toFixed(1), tile: search!.tileM.toFixed(1) }) }}
        </n-alert>
        <n-checkbox
          v-model:checked="rotate"
          data-test="ph-rotate"
        >
          {{ t('ph.rotate') }}
        </n-checkbox>
        <n-space align="center">
          <n-text>{{ t('ph.env') }}</n-text>
          <n-radio-group
            v-model:value="env"
            size="small"
          >
            <n-radio-button value="uvnitr">
              {{ t('ph.inside') }}
            </n-radio-button>
            <n-radio-button value="venku">
              {{ t('ph.outside') }}
            </n-radio-button>
          </n-radio-group>
        </n-space>
        <div
          v-if="search"
          class="gloss"
        >
          <n-space
            align="center"
            :wrap="false"
          >
            <n-text>{{ t('ph.gloss') }}</n-text>
            <n-slider
              v-model:value="gloss"
              :min="0"
              :max="GLOSS_MAX"
              :step="0.01"
              :marks="{ 0: t('ph.glossMatte'), [search.gloss.profile]: t('ph.glossProfile') }"
              style="width: 260px"
              data-test="ph-gloss"
            />
            <n-text
              strong
              data-test="ph-gloss-value"
            >
              {{ gloss === 0 ? t('ph.glossMatte') : gloss.toFixed(2) }}
            </n-text>
          </n-space>
          <n-text
            depth="3"
            class="gloss-hint"
          >
            {{ search.gloss.original === false ? t('ph.glossOriginalMatte') : search.gloss.original ? t('ph.glossOriginalGlossy') : '' }}
            {{ t('ph.glossHint') }}
          </n-text>
        </div>
        <n-alert
          v-if="search?.conflicts.length"
          type="info"
          data-test="ph-conflicts"
        >
          {{ t('ph.conflicts', { list: search.conflicts.join(', ') }) }}
        </n-alert>
        <n-space align="center">
          <n-button
            type="primary"
            :disabled="!selected || !search?.supported || blocked || glossing || reverting"
            :loading="applying"
            data-test="ph-apply"
            @click="apply"
          >
            {{ t('ph.apply') }}
          </n-button>
          <n-button
            v-if="glossChanged"
            :disabled="blocked || applying || reverting"
            :loading="glossing"
            data-test="ph-gloss-apply"
            @click="changeGloss"
          >
            {{ t('ph.glossApply') }}
          </n-button>
          <n-popconfirm
            v-if="search?.previous"
            :positive-text="t('ph.revertYes')"
            :negative-text="t('detail.removeNo')"
            @positive-click="revert"
          >
            <template #trigger>
              <n-button
                :disabled="blocked || applying || glossing"
                :loading="reverting"
                data-test="ph-revert"
              >
                {{ t('ph.revert') }}
              </n-button>
            </template>
            {{ t('ph.revertConfirm', { previous: search.previous }) }}
          </n-popconfirm>
          <n-button
            v-if="search?.current"
            :disabled="applying || reverting || glossing"
            data-test="ph-deployed"
            @click="showDeployed = true"
          >
            {{ t('dm.open') }}
          </n-button>
          <n-button @click="open = false">
            {{ t('ph.close') }}
          </n-button>
          <n-text
            v-if="applying || reverting || glossing"
            depth="3"
          >
            {{ applying ? t('ph.applying') : reverting ? t('ph.reverting') : t('ph.glossing') }}
          </n-text>
          <n-text
            v-if="host.status?.gameRunning"
            type="warning"
          >
            {{ t('detail.gameRunning') }}
          </n-text>
        </n-space>
        <step-progress :active="applying || reverting || glossing" />
        <n-alert
          v-if="result"
          :type="result.ok ? 'success' : 'error'"
          closable
          @close="result = null"
        >
          {{ result.text }}
        </n-alert>
        <n-text
          depth="3"
          class="license"
        >
          {{ t('ph.license') }}
        </n-text>
      </div>
    </div>
    <deployed-material-dialog
      v-model:show="showDeployed"
      @update:show="(v: boolean) => { if (!v) void load() }"
    />
  </n-modal>
</template>

<style scoped>
.ph { display: flex; gap: 16px; min-height: 520px; }
.left { flex: 1 1 auto; min-width: 0; display: flex; flex-direction: column; gap: 8px; }
.right { flex: 0 0 auto; display: flex; flex-direction: column; gap: 10px; width: 612px; }
.kind { font-size: 12px; }
.grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(120px, 1fr)); gap: 8px; max-height: 64vh; overflow: auto; padding: 2px; }
.cand { display: flex; flex-direction: column; gap: 2px; align-items: flex-start; padding: 4px; border: 2px solid transparent; border-radius: 6px; background: none; color: inherit; cursor: pointer; text-align: left; font: inherit; }
.cand:hover { border-color: var(--al-border); }
.cand.sel { border-color: var(--al-accent); }
.cand img { width: 100%; aspect-ratio: 1; object-fit: cover; border-radius: 4px; }
.name { font-size: 12px; font-weight: 600; }
.size { font-size: 11px; opacity: 0.7; }
figure { margin: 0; display: flex; flex-direction: column; gap: 4px; }
figcaption { font-size: 12px; opacity: 0.7; }
.box { background-repeat: repeat; background-position: 0 0; border-radius: 4px; }
.clip { overflow: hidden; background: var(--al-border); }
.license { font-size: 11px; }
@media (max-width: 900px) { .ph { flex-direction: column; } .right { width: auto; } }
.gloss-hint {
  display: block;
  font-size: 12px;
}
</style>
