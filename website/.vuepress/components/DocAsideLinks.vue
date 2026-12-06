<script setup lang="ts">
import VPIcon from '@theme/VPIcon.vue'

const links = [
  {
    icon: 'lucide:star',
    text: '在 GitHub 上 Star',
    href: 'https://github.com/FelixHenrikChristian/RocoPilot',
  },
  {
    icon: 'lucide:circle-dot',
    text: '遇到问题？',
    href: 'https://github.com/FelixHenrikChristian/RocoPilot/issues',
  },
]
</script>

<template>
  <nav class="rp-aside-links" aria-label="社区与反馈">
    <a
      v-for="item in links"
      :key="item.href"
      class="rp-aside-link"
      :href="item.href"
      target="_blank"
      rel="noopener noreferrer"
    >
      <span class="rp-aside-link-left">
        <VPIcon :name="item.icon" size="14px" />
        <span>{{ item.text }}</span>
      </span>
      <VPIcon class="rp-aside-link-arrow" name="lucide:arrow-right" size="13px" />
    </a>
  </nav>
</template>

<style scoped>
.rp-aside-links {
  display: flex;
  flex-direction: column;
  gap: 2px;
  margin-top: 16px;
  padding-top: 14px;
  border-top: 1px solid var(--vp-c-divider);
}

.rp-aside-link {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  padding: 5px 4px;
  font-size: 13px;
  line-height: 1.5;
  color: var(--vp-c-text-2);
  text-decoration: none;
  transition: color var(--vp-t-color);
}

.rp-aside-link:hover {
  color: var(--vp-c-brand-1);
}

.rp-aside-link-left {
  display: inline-flex;
  align-items: center;
  gap: 8px;
  min-width: 0;
}

.rp-aside-link-arrow {
  flex-shrink: 0;
  opacity: 0.7;
  transition: transform 0.2s ease, opacity 0.2s ease;
}

.rp-aside-link:hover .rp-aside-link-arrow {
  opacity: 1;
  transform: translateX(2px);
}
</style>
