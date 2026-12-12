import { createInjectionState, useMediaQuery, useMounted, useStorage } from '@vueuse/core'
import { computed, shallowRef, watch } from 'vue'

type Controls = Pick<typeof import('nuxt-vue-liquid-glass'), 'GlassLens' | 'GlassLayer' | 'GlassTabs' | 'Switch'>

export const [provideLiquidGlass, useLiquidGlass] = createInjectionState(() => {
  const preference = useStorage('rocopilot:reader:glass', true, undefined, {
    initOnMounted: true,
    writeDefaults: false,
  })
  // 等浏览器读完本地偏好再应用主题，避免关闭过玻璃的用户刷新时先看到玻璃效果。
  const mounted = useMounted()
  const enabled = computed({
    get: () => mounted.value && preference.value,
    set: (value: boolean) => { preference.value = value },
  })
  const reduced = useMediaQuery('(prefers-reduced-motion: reduce), (forced-colors: active)')
  const controls = shallowRef<Controls>()
  const readerOpened = shallowRef(false)

  watch(enabled, active => {
    document.documentElement.toggleAttribute('data-reader-glass', active)
  })

  // 首次打开阅读设置时也加载开关，使它在启用、关闭主题时都能保持焦点和动画。
  const requested = computed(() => (enabled.value || readerOpened.value) && !reduced.value)
  watch(requested, async (load) => {
    if (!load || controls.value)
      return

    try {
      const { GlassLens, GlassLayer, GlassTabs, Switch } = await import('nuxt-vue-liquid-glass')
      controls.value = { GlassLens, GlassLayer, GlassTabs, Switch }
    }
    catch (error) {
      console.warn('液态玻璃组件加载失败，继续使用默认控件。', error)
    }
  })

  return {
    enabled,
    readerOpened,
    switchControl: computed(() => reduced.value ? undefined : controls.value?.Switch),
    components: computed(() => enabled.value && !reduced.value ? controls.value : undefined),
  }
})

// GlassLens 接管拖动时会写入 touch-action。无 WebGL 时，松手后激活指针下的链接或选项。
export function useTabDrag() {
  const selector = 'a, [role="radio"]'
  let start: HTMLElement | null = null

  function cancel() {
    start = null
  }

  function pointerdown(event: PointerEvent) {
    const group = event.currentTarget as HTMLElement
    if (group.style.touchAction || !event.isPrimary || event.button !== 0)
      return
    if (event.ctrlKey || event.shiftKey || event.altKey || event.metaKey)
      return
    start = (event.target as Element).closest<HTMLElement>(selector)
  }

  function pointerup(event: PointerEvent) {
    if (!start || !event.isPrimary)
      return
    const target = document.elementFromPoint(event.clientX, event.clientY)?.closest<HTMLElement>(selector)
    if (target && target !== start && (event.currentTarget as HTMLElement).contains(target))
      target.click()
    cancel()
  }

  return { pointerdown, pointerup, pointerleave: cancel, pointercancel: cancel }
}
