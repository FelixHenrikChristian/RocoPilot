<script setup lang="ts">
import VPIcon from '@theme/VPIcon.vue'
import { useMediaQuery } from '@vueuse/core'
import { computed } from 'vue'
import { RouteLink } from 'vuepress/client'
import VPNavBarMenu from 'vuepress-theme-plume/components/Nav/VPNavBarMenu.vue'
import { useData, useNavbarData } from 'vuepress-theme-plume/composables'
import { useLiquidGlass, useTabDrag } from '../liquidGlass'

const { components } = useLiquidGlass()!
const drag = useTabDrag()
const desktop = useMediaQuery('(min-width: 768px)')
const navbar = useNavbarData()
const { page } = useData()

// 导航包含分组或外链时，继续用 Plume 原菜单。
const items = computed(() => {
  const links = navbar.value.filter(item => 'link' in item)
  const internal = links.every(item =>
    item.link.startsWith('/') && !item.link.startsWith('//') && !item.target,
  )
  if (links.length !== navbar.value.length || !internal)
    return []
  return links
})

const current = computed(() => items.value.findIndex(item => item.activeMatch
  ? new RegExp(item.activeMatch).test(page.value.path)
  : item.link === page.value.path,
))

function moveFocus(event: KeyboardEvent, index: number) {
  const nav = (event.currentTarget as HTMLAnchorElement).parentElement!
  const links = nav.querySelectorAll('a')
  const destinations: Record<string, number> = {
    ArrowLeft: (index + links.length - 1) % links.length,
    ArrowRight: (index + 1) % links.length,
    Home: 0,
    End: links.length - 1,
  }
  const next = destinations[event.key]
  if (next === undefined)
    return
  event.preventDefault()
  links[next].focus()
}
</script>

<template>
  <nav
    v-if="components && desktop && current >= 0"
    class="vp-navbar-menu rp-glass-tabs rp-nav-tabs"
    aria-label="主导航"
    data-glass-host
    :style="{ '--tab-index': current }"
    v-on="drag"
  >
    <!-- 复用 GlassTabs 的滑动镜片。内层 tab 供镜片识别拖动区域，外层保留真正的导航链接。 -->
    <components.GlassLens :value="current" orientation="horizontal" />
    <RouteLink
      v-for="(item, index) in items"
      :key="item.link"
      :to="item.link"
      :aria-label="item.text"
      :aria-current="index === current ? 'page' : undefined"
      draggable="false"
      @keydown.exact="moveFocus($event, index)"
    >
      <span role="tab" aria-hidden="true" class="tab">
        <span v-if="index === current" data-glass-highlight />
        <VPIcon v-if="item.icon" :name="item.icon" :size="16" />
        {{ item.text }}
      </span>
    </RouteLink>
  </nav>
  <VPNavBarMenu v-else />
</template>

<style scoped>
.rp-nav-tabs {
  --tab-width: 76px;
  --tab-padding: 4px;
  flex: none;
  backdrop-filter: blur(12px);
}

.tab {
  display: flex;
  gap: 6px;
  align-items: center;
  justify-content: center;
  width: var(--tab-width);
  height: 32px;
  font-size: 14px;
  font-weight: 500;
  line-height: 1;
}
</style>
