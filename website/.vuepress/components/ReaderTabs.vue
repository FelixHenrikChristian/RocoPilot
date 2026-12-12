<script setup lang="ts" generic="T extends string">
import { computed } from 'vue'
import { useLiquidGlass, useTabDrag } from '../liquidGlass'

const props = defineProps<{
  label: string
  options: { value: T, label: string | undefined }[]
}>()
const selected = defineModel<T>({ required: true })
const current = computed(() => props.options.findIndex(item => item.value === selected.value))
const { components } = useLiquidGlass()!
const drag = useTabDrag()

// GlassTabs 自带方向键操作，补上 Plume 原有的首尾快捷键。
function selectBoundary(event: KeyboardEvent) {
  const items = (event.currentTarget as HTMLElement).querySelectorAll<HTMLButtonElement>('[role="radio"]')
  const target = event.key === 'Home' ? items[0] : items[items.length - 1]
  event.preventDefault()
  target.focus()
  target.click()
}
</script>

<template>
  <div v-if="components && options.length" @keydown.home.end.exact="selectBoundary">
    <p class="rp-label">{{ label }}</p>
    <components.GlassTabs
      v-model="selected"
      class="rp-glass-tabs rp-reader-tabs"
      :aria-label="label"
      :options="options"
      :style="{ '--tab-count': options.length, '--tab-index': current }"
      v-on="drag"
    />
  </div>
</template>

<style scoped>
.rp-label {
  margin-bottom: 6px;
  font-size: 12px;
  color: var(--vp-c-text-2);
}

.rp-reader-tabs {
  --tab-padding: 3px;
  --tab-width: calc((100% - 2 * var(--tab-padding)) / var(--tab-count));
}

.rp-reader-tabs :deep([role="radio"]) {
  flex: 1;
  height: 26px;
  font-size: 12px;
}
</style>
