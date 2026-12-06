<script setup lang="ts">
import VPIcon from '@theme/VPIcon.vue'
import { withBase } from 'vuepress/client'

interface ShowcaseHighlight {
  icon: string
  title: string
  description: string
}

interface ShowcaseItem {
  badge: string
  title: string
  description: string
  image: string
  alt?: string
  reverse?: boolean
  link?: string
  linkText?: string
  highlights: ShowcaseHighlight[]
}

defineProps<{
  items?: ShowcaseItem[]
}>()
</script>

<template>
  <section v-if="items?.length" class="rp-showcase-section">
    <div class="rp-showcase-divider" aria-hidden="true" />
    <div class="rp-showcase-container">
      <article
        v-for="(item, idx) in items"
        :key="item.title || idx"
        class="rp-showcase-row"
        :class="{ 'is-reverse': item.reverse }"
      >
        <div class="rp-showcase-media">
          <div class="rp-window-frame">
            <img
              class="rp-window-img"
              :src="withBase(item.image)"
              :alt="item.alt || item.title"
              loading="lazy"
            >
          </div>
        </div>

        <div class="rp-showcase-content">
          <span v-if="item.badge" class="rp-showcase-badge">
            <span class="rp-badge-dot" aria-hidden="true" />
            {{ item.badge }}
          </span>

          <h2 class="rp-showcase-title">
            {{ item.title }}
          </h2>

          <p class="rp-showcase-desc">
            {{ item.description }}
          </p>

          <ul v-if="item.highlights?.length" class="rp-highlight-list">
            <li v-for="hl in item.highlights" :key="hl.title" class="rp-highlight-item">
              <div class="rp-highlight-icon" aria-hidden="true">
                <VPIcon :name="hl.icon" size="18" />
              </div>
              <div class="rp-highlight-text">
                <h3>{{ hl.title }}</h3>
                <p>{{ hl.description }}</p>
              </div>
            </li>
          </ul>

          <a v-if="item.link" class="rp-showcase-link" :href="withBase(item.link)">
            <span>{{ item.linkText || '查看详细文档' }}</span>
            <VPIcon class="rp-link-arrow" name="lucide:arrow-right" size="15" />
          </a>
        </div>
      </article>
    </div>
  </section>
</template>

<style>
.rp-showcase-section {
  position: relative;
  width: 100%;
  padding: 20px 24px 88px;
}

.rp-showcase-divider {
  max-width: 1152px;
  height: 1px;
  margin: 0 auto 64px;
  background: linear-gradient(
    90deg,
    transparent 0%,
    var(--vp-c-divider) 18%,
    var(--vp-c-divider) 82%,
    transparent 100%
  );
}

.rp-showcase-container {
  display: flex;
  flex-direction: column;
  gap: 72px;
  max-width: 1152px;
  margin: 0 auto;
}

.rp-showcase-row {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: 32px;
  align-items: center;
}

/* 截图视窗：无黑边、内嵌 1px 玻璃细边与柔和层次投影 */
.rp-showcase-media {
  position: relative;
  min-width: 0;
}

.rp-window-frame {
  position: relative;
  overflow: hidden;
  border-radius: 12px;
  background: #1d2124;
  box-shadow:
    0 22px 48px -14px rgb(15 23 42 / 0.20),
    0 8px 18px -6px rgb(15 23 42 / 0.10);
  transition: transform 0.3s ease, box-shadow 0.3s ease;
}

.rp-window-frame::after {
  content: "";
  position: absolute;
  inset: 0;
  border-radius: inherit;
  border: 1px solid rgb(15 23 42 / 0.12);
  box-shadow: inset 0 1px 0 rgb(255 255 255 / 0.16);
  pointer-events: none;
  transition: border-color 0.3s ease;
}

.rp-window-frame:hover {
  transform: translateY(-4px);
  box-shadow:
    0 28px 56px -14px rgb(15 23 42 / 0.26),
    0 10px 24px -6px var(--vp-c-brand-soft);
}

.rp-window-frame:hover::after {
  border-color: var(--vp-c-brand-soft);
}

[data-theme="dark"] .rp-window-frame {
  box-shadow:
    0 24px 56px -12px rgb(0 0 0 / 0.56),
    0 8px 20px -6px rgb(0 0 0 / 0.36);
}

[data-theme="dark"] .rp-window-frame::after {
  border-color: rgb(255 255 255 / 0.11);
  box-shadow: inset 0 1px 0 rgb(255 255 255 / 0.08);
}

[data-theme="dark"] .rp-window-frame:hover {
  box-shadow:
    0 30px 64px -12px rgb(0 0 0 / 0.64),
    0 0 32px -4px var(--vp-c-brand-soft);
}

[data-theme="dark"] .rp-window-frame:hover::after {
  border-color: color-mix(in srgb, var(--vp-c-brand-1) 42%, transparent);
}

.rp-window-img {
  display: block;
  width: 100%;
  height: auto;
}

/* 文案区：徽章 + 标题 + 简介 + 图标要点卡 + 直达文档链接 */
.rp-showcase-content {
  min-width: 0;
}

.rp-showcase-badge {
  display: inline-flex;
  align-items: center;
  gap: 7px;
  padding: 4px 12px;
  margin-bottom: 14px;
  font-size: 12.5px;
  font-weight: 600;
  line-height: 1.4;
  color: var(--vp-c-brand-1);
  background: var(--vp-c-brand-soft);
  border-radius: 999px;
}

.rp-badge-dot {
  width: 6px;
  height: 6px;
  border-radius: 50%;
  background: var(--vp-c-brand-1);
}

.rp-showcase-title {
  margin: 0 0 12px;
  font-size: 26px;
  font-weight: 700;
  line-height: 1.28;
  letter-spacing: -0.02em;
  color: var(--vp-c-text-1);
}

.rp-showcase-desc {
  margin: 0 0 22px;
  font-size: 15.5px;
  line-height: 1.7;
  color: var(--vp-c-text-2);
}

.rp-highlight-list {
  display: flex;
  flex-direction: column;
  gap: 12px;
  margin: 0;
  padding: 0;
  list-style: none;
}

.rp-highlight-item {
  display: flex;
  align-items: flex-start;
  gap: 14px;
  padding: 14px 16px;
  background: var(--vp-c-bg-soft);
  border: 1px solid var(--vp-c-divider);
  border-radius: 12px;
  transition: border-color 0.25s ease, background-color 0.25s ease;
}

.rp-highlight-item:hover {
  border-color: color-mix(in srgb, var(--vp-c-brand-1) 36%, var(--vp-c-divider));
}

.rp-highlight-icon {
  display: flex;
  flex: 0 0 36px;
  align-items: center;
  justify-content: center;
  width: 36px;
  height: 36px;
  margin-top: 1px;
  color: var(--vp-c-brand-1);
  background: var(--vp-c-brand-soft);
  border-radius: 10px;
}

.rp-highlight-text {
  min-width: 0;
}

.rp-highlight-text h3 {
  margin: 0 0 4px;
  font-size: 15px;
  font-weight: 600;
  line-height: 1.4;
  color: var(--vp-c-text-1);
}

.rp-highlight-text p {
  margin: 0;
  font-size: 13.5px;
  line-height: 1.62;
  color: var(--vp-c-text-2);
}

.rp-showcase-link {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  margin-top: 20px;
  font-size: 14.5px;
  font-weight: 600;
  color: var(--vp-c-brand-1);
  text-decoration: none;
  transition: color 0.2s ease;
}

.rp-showcase-link:hover {
  color: var(--vp-c-brand-2);
}

.rp-link-arrow {
  transition: transform 0.2s ease;
}

.rp-showcase-link:hover .rp-link-arrow {
  transform: translateX(4px);
}

@media (min-width: 640px) {
  .rp-showcase-section {
    padding: 28px 48px 100px;
  }

  .rp-showcase-title {
    font-size: 30px;
  }
}

@media (min-width: 960px) {
  .rp-showcase-section {
    padding: 32px 64px 112px;
  }

  .rp-showcase-divider {
    margin-bottom: 84px;
  }

  .rp-showcase-container {
    gap: 104px;
  }

  .rp-showcase-row {
    grid-template-columns: minmax(0, 1.15fr) minmax(0, 0.85fr);
    gap: 56px;
  }

  .rp-showcase-row.is-reverse {
    grid-template-columns: minmax(0, 0.85fr) minmax(0, 1.15fr);
  }

  .rp-showcase-row.is-reverse .rp-showcase-media {
    order: 2;
  }

  .rp-showcase-row.is-reverse .rp-showcase-content {
    order: 1;
  }

  .rp-showcase-title {
    font-size: 32px;
  }
}

@media (prefers-reduced-motion: reduce) {
  .rp-window-frame,
  .rp-link-arrow {
    transition: none;
  }

  .rp-window-frame:hover {
    transform: none;
  }
}
</style>
