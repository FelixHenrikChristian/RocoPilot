<script setup lang="ts">
import { ClientOnly } from 'vuepress/client'
import VPReadAid from 'vuepress-theme-plume/components/VPReadAid.vue'
</script>

<template>
  <!-- 辅助线依赖屏幕宽度和本地阅读设置，让首屏与静态页面都先保留占位。 -->
  <ClientOnly>
    <VPReadAid />
  </ClientOnly>
</template>
