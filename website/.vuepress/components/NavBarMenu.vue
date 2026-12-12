<script setup lang="ts">
import VPIcon from '@theme/VPIcon.vue'
import { useMediaQuery } from '@vueuse/core'
import { computed } from 'vue'
import { RouteLink } from 'vuepress/client'
import VPNavBarMenu from 'vuepress-theme-plume/components/Nav/VPNavBarMenu.vue'
import { useData, useNavbarData } from 'vuepress-theme-plume/composables'
import { useLiquidGlass } from '../liquidGlass'

const { components } = useLiquidGlass()!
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

// GlassLens 只在 WebGL 可用时接管手势并设置 touch-action。否则松手时用原链接跳转。
let dragStart: HTMLAnchorElement | null = null

function startDrag(event: PointerEvent) {
  const nav = event.currentTarget as HTMLElement
  if (nav.style.touchAction || !event.isPrimary || event.button !== 0)
    return
  dragStart = (event.target as Element).closest('a')
}

function endDrag(event: PointerEvent) {
  if (!dragStart || !event.isPrimary)
    return
  const target = document.elementFromPoint(event.clientX, event.clientY)?.closest('a')
  if (target && target !== dragStart && (event.currentTarget as HTMLElement).contains(target))
    target.click()
  dragStart = null
}
</script>

<template>
  <nav
    v-if="components && desktop && current >= 0"
    class="vp-navbar-menu rp-nav-tabs"
    aria-label="主导航"
    data-glass-host
    :style="{ '--tab-index': current }"
    @pointerdown.exact="startDrag"
    @pointerup="endDrag"
    @pointerleave="dragStart = null"
    @pointercancel="dragStart = null"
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
  --tab-fill: var(--vp-c-bg-elv);
  position: relative;
  display: flex;
  flex: none;
  isolation: isolate;
  padding: 4px;
  background: color-mix(in srgb, var(--vp-c-text-1) 7%, transparent);
  border-radius: 20px;
  backdrop-filter: blur(12px);
  touch-action: pan-y;
  user-select: none;
}

[data-theme="dark"] .rp-nav-tabs {
  --tab-fill: color-mix(in srgb, var(--vp-c-bg-elv) 77%, var(--vp-c-brand-1));
  background: color-mix(in srgb, var(--vp-c-bg-elv) 60%, transparent);
  box-shadow: inset 0 0 0 1px rgb(255 255 255 / 0.075);
}

.rp-nav-tabs a {
  color: var(--vp-c-text-1);
  border-radius: 16px;
  transition: color 0.18s;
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

.rp-nav-tabs a:is([aria-current], :hover, :focus-visible) {
  color: var(--vp-c-brand-1);
}

.rp-nav-tabs[data-glass-traveling] a {
  color: var(--vp-c-text-1);
  transition: none;
}

.rp-nav-tabs a:focus-visible {
  outline: 2px solid var(--vp-c-brand-1);
}

/* 镜片读取当前选项的位置、圆角和底色。静止时和无 WebGL 时共用一个可滑动的底片。 */
[data-glass-highlight],
.rp-nav-tabs::before {
  position: absolute;
  background-color: var(--tab-fill);
  border-radius: 16px;
}

.rp-nav-tabs::before {
  inset: 4px auto 4px 4px;
  z-index: -1;
  width: var(--tab-width);
  content: "";
  pointer-events: none;
  box-shadow: inset 0 1px var(--rp-glass-shine), 0 1px 4px rgb(0 0 0 / 0.13);
  transform: translateX(calc(var(--tab-index) * 100%));
  transition: transform 0.3s cubic-bezier(0.2, 0.85, 0.32, 1.08);
}

.rp-nav-tabs[data-glass-moving]::before {
  opacity: 0;
  transition: none;
}
</style>
