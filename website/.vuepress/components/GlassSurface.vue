<script lang="ts">
import type { GlassOptics } from 'nuxt-vue-liquid-glass'

// 大卡片由 CSS 绘制投影，避免 WebGL 为投影扩大画布、裁切边缘。
const cardOptics: GlassOptics = {
  shadow: 0,
  bevel: 0.55,
  inner: 0.4,
  light: 0.65,
  borderColor: '#fff',
  borderAlpha: 0.22,
}
</script>

<script setup lang="ts">
import { useReaderPreferences } from 'vuepress-theme-plume/composables'
import { useLiquidGlass } from '../liquidGlass'

defineProps<{
  except?: string
  trigger?: string
  tinted?: boolean
  card?: boolean
}>()

const { enabled, components } = useLiquidGlass()!
const { prefs } = useReaderPreferences()
</script>

<template>
  <span v-if="enabled" class="rp-glass-surface" :class="{ tinted }" data-glass-host aria-hidden="true">
    <components.GlassLayer
      v-if="components"
      :key="prefs.brand + '-' + prefs.theme"
      :material="tinted ? 'tinted' : 'clear'"
      :optics="card ? cardOptics : undefined"
      :except="except"
      :trigger="trigger"
      :swell="!!trigger"
      :pull="false"
      :blur="4"
      :tint="0.66"
    />
  </span>
</template>
