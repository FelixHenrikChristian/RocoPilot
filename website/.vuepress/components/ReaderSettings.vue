<script setup lang="ts">
import VPSwitch from '@theme/VPSwitch.vue'
import { useEventListener } from '@vueuse/core'
import { useTemplateRef } from 'vue'
import { ClientOnly } from 'vuepress/client'
import VPReaderSettings from 'vuepress-theme-plume/components/VPReaderSettings.vue'
import { useLiquidGlass } from '../liquidGlass'

defineProps<{ compact?: boolean }>()
const { enabled: glass } = useLiquidGlass()!
const option = useTemplateRef<HTMLLabelElement>('option')

// Plume 把「恢复默认」放在设置组件外面，跟随当前面板绑定。
useEventListener(
  () => option.value?.parentElement?.querySelector<HTMLButtonElement>('.reader-header .reset'),
  'click',
  () => { glass.value = false },
)

// 窄屏菜单会在 focusout 时关闭，焦点仍在菜单内时要保留下一次点击。
useEventListener(
  () => option.value?.closest<HTMLElement>('.vp-navbar-extra'),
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
  <VPReaderSettings :compact="compact" />
  <ClientOnly>
    <label ref="option" class="rp-glass-option" :class="{ compact }">
      液态玻璃
      <VPSwitch :aria-checked="glass" aria-label="液态玻璃" @click="glass = !glass" />
    </label>
  </ClientOnly>
</template>

<style scoped>
.rp-glass-option {
  display: flex;
  align-items: center;
  justify-content: space-between;
  margin: 0 16px 16px;
  font-size: 13px;
  font-weight: 500;
  line-height: 20px;
  color: var(--vp-c-text-1);
  cursor: pointer;
}

.rp-glass-option.compact {
  margin: 12px 0 0;
}

.vp-nav-screen-reader .rp-glass-option.compact {
  margin-top: 0;
  padding-bottom: 16px;
}

.vp-switch[aria-checked="true"] {
  background-color: var(--vp-c-brand-1);
  border-color: var(--vp-c-brand-1);
}

.vp-switch[aria-checked="true"] :deep(.check) {
  transform: translateX(18px);
}
</style>
