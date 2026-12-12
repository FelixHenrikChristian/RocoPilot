import { createInjectionState, useMediaQuery, useStorage } from '@vueuse/core'
import { computed, shallowRef, watch } from 'vue'

type Controls = Pick<typeof import('nuxt-vue-liquid-glass'), 'GlassLens' | 'GlassLayer' | 'Switch'>

export const [provideLiquidGlass, useLiquidGlass] = createInjectionState(() => {
  const enabled = useStorage('rocopilot:reader:glass', false, undefined, {
    initOnMounted: true,
    writeDefaults: false,
  })
  const reduced = useMediaQuery('(prefers-reduced-motion: reduce), (forced-colors: active)')
  const controls = shallowRef<Controls>()

  watch(enabled, active => {
    document.documentElement.toggleAttribute('data-reader-glass', active)
  })

  // 加载期间和减少动态效果时，保留可操作的 Plume 导航和开关。
  watch([enabled, reduced], async ([active, reduce]) => {
    if (!active || reduce || controls.value)
      return

    try {
      const { GlassLens, GlassLayer, Switch } = await import('nuxt-vue-liquid-glass')
      controls.value = { GlassLens, GlassLayer, Switch }
    }
    catch (error) {
      console.warn('液态玻璃组件加载失败，继续使用默认控件。', error)
    }
  })

  return {
    enabled,
    components: computed(() => enabled.value && !reduced.value ? controls.value : undefined),
  }
})
