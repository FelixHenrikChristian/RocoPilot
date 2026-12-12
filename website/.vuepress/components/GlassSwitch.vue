<script setup lang="ts">
import { ref, watch } from 'vue'
import { useData, useReaderPreferences } from 'vuepress-theme-plume/composables'
import { useLiquidGlass } from '../liquidGlass'

defineProps<{ label: string }>()
const checked = defineModel<boolean>({ required: true })
const { components } = useLiquidGlass()!
const { isDark } = useData()
const { prefs } = useReaderPreferences()

// 画布需要实际色值，直接传 CSS 变量不会跟随主题色变化。
const color = ref<string>()
watch([isDark, () => prefs.value.brand], () => {
  color.value = getComputedStyle(document.documentElement).getPropertyValue('--vp-c-brand-2').trim()
}, { immediate: true, flush: 'post' })
</script>

<template>
  <components.Switch
    v-if="components"
    v-model="checked"
    class="rp-glass-switch"
    size="sm"
    label-side="left"
    :color="color"
  >
    <slot>{{ label }}</slot>
  </components.Switch>
</template>

<style scoped>
.rp-glass-switch {
  position: relative;
  display: inline-flex;
  flex-direction: row-reverse;
  align-items: center;
  vertical-align: middle;
}

.rp-glass-switch :deep(label) {
  flex: 1;
  cursor: pointer;
}

.rp-glass-switch :deep([role="switch"]) {
  position: relative;
  flex: none;
  border-radius: 100px;
  cursor: pointer;
  touch-action: none;
}

.rp-glass-switch :deep([role="switch"]:focus-visible) {
  outline: 2px solid var(--vp-c-brand-1);
  outline-offset: 3px;
}

.rp-glass-switch :deep(canvas) {
  position: absolute;
  max-width: none;
  pointer-events: none;
}

/* 画布尚未就绪或 WebGL 不可用时的滑块。 */
.rp-glass-switch :deep([role="switch"] > span) {
  position: absolute;
  inset-block: 7.5%;
  width: 59%;
  background: white;
  border-radius: 100px;
  box-shadow: 0 1px 3px rgb(0 0 0 / 0.16);
  transition: left 0.26s ease-out;
}
</style>
