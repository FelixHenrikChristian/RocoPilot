<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import VPSwitchAppearance from 'vuepress-theme-plume/components/VPSwitchAppearance.vue'
import { useData, useReaderPreferences } from 'vuepress-theme-plume/composables'
import { useLiquidGlass } from '../liquidGlass'

const { components } = useLiquidGlass()!
const { isDark, theme } = useData()
const { prefs } = useReaderPreferences()
const title = computed(() => isDark.value
  ? theme.value.lightModeSwitchTitle || '切换到浅色模式'
  : theme.value.darkModeSwitchTitle || '切换到深色模式',
)

// Switch 用画布绘制轨道，需要传入主题色的实际色值。
const color = ref<string>()
watch([components, isDark, () => prefs.value.brand], () => {
  if (components.value)
    color.value = getComputedStyle(document.documentElement).getPropertyValue('--vp-c-brand-2').trim()
}, { immediate: true, flush: 'post' })
</script>

<template>
  <components.Switch
    v-if="components"
    v-model="isDark"
    class="rp-appearance"
    size="sm"
    :title="title"
    :color="color"
  >
    <span class="visually-hidden">{{ title }}</span>
    <span aria-hidden="true" :class="isDark ? 'vpi-moon' : 'vpi-sun'" />
  </components.Switch>
  <VPSwitchAppearance v-else />
</template>

<style scoped>
.rp-appearance {
  position: relative;
  display: inline-flex;
  align-items: center;
  vertical-align: middle;
}

.rp-appearance :deep([role="switch"]) {
  position: relative;
  flex: none;
  border-radius: 100px;
  cursor: pointer;
  touch-action: none;
}

.rp-appearance :deep([role="switch"]:focus-visible) {
  outline: 2px solid var(--vp-c-brand-1);
  outline-offset: 3px;
}

.rp-appearance :deep(canvas) {
  position: absolute;
  max-width: none;
  pointer-events: none;
}

/* 画布尚未就绪或 WebGL 不可用时的滑块。 */
.rp-appearance :deep([role="switch"] > span) {
  position: absolute;
  inset-block: 7.5%;
  width: 59%;
  background: white;
  border-radius: 100px;
  box-shadow: 0 1px 3px rgb(0 0 0 / 0.16);
  transition: left 0.26s ease-out;
}

.rp-appearance .vpi-sun,
.rp-appearance .vpi-moon {
  position: absolute;
  top: calc(50% - 6px);
  width: 12px;
  height: 12px;
  color: #354754;
  pointer-events: none;
}

.rp-appearance .vpi-sun {
  right: 4px;
}

.rp-appearance .vpi-moon {
  left: 4px;
  color: white;
}
</style>
