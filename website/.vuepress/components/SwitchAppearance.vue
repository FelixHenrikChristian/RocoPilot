<script setup lang="ts">
import { computed } from 'vue'
import VPSwitchAppearance from 'vuepress-theme-plume/components/VPSwitchAppearance.vue'
import { useData } from 'vuepress-theme-plume/composables'
import { useLiquidGlass } from '../liquidGlass'
import GlassSwitch from './GlassSwitch.vue'

const { components } = useLiquidGlass()!
const { isDark, theme } = useData()
const title = computed(() => isDark.value
  ? theme.value.lightModeSwitchTitle || '切换到浅色模式'
  : theme.value.darkModeSwitchTitle || '切换到深色模式',
)
</script>

<template>
  <GlassSwitch
    v-if="components"
    v-model="isDark"
    class="rp-appearance"
    :label="title"
    :title="title"
  >
    <span class="visually-hidden">{{ title }}</span>
    <span aria-hidden="true" :class="isDark ? 'vpi-moon' : 'vpi-sun'" />
  </GlassSwitch>
  <VPSwitchAppearance v-else />
</template>

<style scoped>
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
