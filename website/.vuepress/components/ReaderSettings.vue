<script setup lang="ts">
import VPSwitch from '@theme/VPSwitch.vue'
import { useEventListener } from '@vueuse/core'
import { computed, useTemplateRef } from 'vue'
import { ClientOnly } from 'vuepress/client'
import VPReaderSettings from 'vuepress-theme-plume/components/VPReaderSettings.vue'
import { useData, useReaderPreferences } from 'vuepress-theme-plume/composables'
import type { ReaderAidMode, ReaderWidthPreset } from 'vuepress-theme-plume/shared'
import { useLiquidGlass } from '../liquidGlass'
import GlassSwitch from './GlassSwitch.vue'
import ReaderTabs from './ReaderTabs.vue'

defineProps<{ compact?: boolean }>()
const { enabled: glass, components, readerOpened, switchControl } = useLiquidGlass()!
const { theme } = useData()
const { options, prefs, aid, aidModes, mobile, setPreference } = useReaderPreferences()
const panel = useTemplateRef<HTMLElement>('panel')

const widthItems = computed(() => {
  if (!options.value?.width)
    return []

  const labels = {
    narrow: theme.value.readerWidthNarrowText,
    wide: theme.value.readerWidthWideText,
    full: theme.value.readerWidthFullText,
  }
  return [
    { value: 'standard' as const, label: theme.value.readerWidthStandardText },
    ...options.value.width.presets.map(value => ({ value, label: labels[value] })),
  ]
})

const aidItems = computed(() => {
  const labels = {
    mask: theme.value.readerAidMaskText,
    left: theme.value.readerAidLeftText,
    right: theme.value.readerAidRightText,
  }
  return [
    { value: 'off' as const, label: theme.value.readerAidOffText },
    ...aidModes.value.map(value => ({ value, label: labels[value] })),
  ]
})

// 标准宽度沿用默认值，关闭辅助线则要显式保存，否则会回到站点配置的左侧辅助线。
function selectWidth(value: ReaderWidthPreset | 'standard') {
  setPreference('width', value === 'standard' ? undefined : value)
}

function selectAid(value: ReaderAidMode | 'off') {
  setPreference('aid', value)
}

const focus = computed({
  get: () => prefs.value.focus === true,
  set: (value: boolean) => setPreference('focus', value || undefined),
})

useEventListener(
  () => panel.value?.closest<HTMLElement>('.vp-navbar-reader, .vp-navbar-extra, .vp-nav-screen-reader'),
  ['focusin', 'pointerenter', 'click'],
  () => { readerOpened.value = true },
)

// Plume 把「恢复默认」放在设置组件外面，跟随当前面板绑定。
useEventListener(
  () => panel.value?.parentElement?.querySelector<HTMLButtonElement>('.reader-header .reset'),
  'click',
  () => { glass.value = false },
)

// 窄屏菜单会在 focusout 时关闭，焦点仍在菜单内时要保留下一次点击。
useEventListener(
  () => panel.value?.closest<HTMLElement>('.vp-navbar-extra'),
  'focusout',
  (event) => {
    if (event.currentTarget instanceof HTMLElement && event.relatedTarget instanceof Node
      && event.currentTarget.contains(event.relatedTarget))
      event.stopPropagation()
  },
  { capture: true },
)
</script>

<template>
  <ClientOnly>
    <div ref="panel" class="rp-reader" :class="{ compact, 'with-glass': components && !mobile }">
      <VPReaderSettings :compact="compact" />
      <template v-if="components && !mobile">
        <ReaderTabs
          :label="theme.readerWidthText ?? '内容宽度'"
          :options="widthItems"
          :model-value="prefs.width ?? 'standard'"
          @update:model-value="selectWidth"
        />
        <ReaderTabs
          v-if="aidModes.length"
          :label="theme.readerAidText ?? '阅读辅助线'"
          :options="aidItems"
          :model-value="aid ?? 'off'"
          @update:model-value="selectAid"
        />
        <GlassSwitch v-if="options?.focusMode" v-model="focus" :label="theme.readerFocusModeText ?? '专注模式'" />
      </template>
      <GlassSwitch v-if="switchControl" v-model="glass" class="rp-glass-option" label="液态玻璃" />
      <label v-else class="rp-glass-option">
        液态玻璃
        <VPSwitch :aria-checked="glass" aria-label="液态玻璃" @click="glass = !glass" />
      </label>
    </div>
  </ClientOnly>
</template>

<style scoped>
.rp-reader {
  display: flex;
  flex-direction: column;
  gap: 16px;
  padding: 16px;
  font-size: 13px;
  font-weight: 500;
  line-height: 20px;
  color: var(--vp-c-text-1);
}

.rp-reader.compact {
  gap: 12px;
  padding: 0;
}

.vp-nav-screen-reader .rp-reader.compact {
  padding-bottom: 16px;
}

.rp-reader :deep(.vp-reader-settings) {
  display: contents;
}

/* Plume 的背景、主题色和键盘操作保持原样，只替换两组单选项和专注模式。 */
.rp-reader.with-glass :deep(.vp-reader-settings > div:has(> .options, > .row)) {
  display: none;
}

label.rp-glass-option {
  display: flex;
  align-items: center;
  justify-content: space-between;
  cursor: pointer;
}

.vp-switch[aria-checked="true"] {
  background-color: var(--vp-c-brand-1);
  border-color: var(--vp-c-brand-1);
}

.vp-switch[aria-checked="true"] :deep(.check) {
  transform: translateX(18px);
}
</style>
