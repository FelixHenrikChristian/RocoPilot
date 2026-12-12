<script setup lang="ts">
import VPIcon from '@theme/VPIcon.vue'
import { onMounted, ref } from 'vue'
import { withBase } from 'vuepress/client'
import GlassSurface from './GlassSurface.vue'

interface ReleaseInfo {
  tag: string
  date: string
  url: string
}

const r2Url = 'https://pub-749777b9646245b7bc1b15efee2b9b24.r2.dev/RocoPilot.Install.exe'
const githubDownloadUrl = 'https://github.com/FelixHenrikChristian/RocoPilot/releases/latest/download/RocoPilot.Install.exe'
const githubReleasesUrl = 'https://github.com/FelixHenrikChristian/RocoPilot/releases'

const logoSrc = withBase('/logo.png')
const installDocUrl = withBase('/document/guide/install.html')
const driverDocUrl = withBase('/document/guide/driver.html')
const launchDocUrl = withBase('/document/launch/task.html')

const release = ref<ReleaseInfo | null>(null)

onMounted(async () => {
  try {
    const controller = new AbortController()
    const timer = window.setTimeout(() => controller.abort(), 4500)
    const res = await fetch('https://api.github.com/repos/FelixHenrikChristian/RocoPilot/releases/latest', {
      headers: { Accept: 'application/vnd.github+json' },
      signal: controller.signal,
    })
    window.clearTimeout(timer)
    if (!res.ok)
      return
    const data = await res.json()
    if (data?.tag_name) {
      const dateStr = typeof data.published_at === 'string' ? data.published_at.slice(0, 10) : ''
      release.value = {
        tag: data.tag_name,
        date: dateStr,
        url: typeof data.html_url === 'string' ? data.html_url : githubReleasesUrl,
      }
    }
  }
  catch {
    // 静默回退到静态文案，不影响页面展示与下载
  }
})
</script>

<template>
  <div class="rp-download">
    <!-- Hero Header -->
    <section class="rp-dl-hero">
      <div class="rp-dl-logo-wrap">
        <img class="rp-dl-logo" :src="logoSrc" alt="RocoPilot" width="56" height="56">
      </div>

      <h1 class="rp-dl-title">
        下载 RocoPilot
      </h1>

      <p class="rp-dl-subtitle">
        面向《洛克王国：世界》的 Windows 桌面辅助工具，开源免费，开箱即用。
      </p>

      <div class="rp-dl-meta-pills">
        <a
          v-if="release"
          class="rp-pill rp-pill-brand"
          :href="release.url"
          target="_blank"
          rel="noopener noreferrer"
        >
          <span class="rp-dot" />
          最新版本 {{ release.tag }}
          <span v-if="release.date" class="rp-pill-dim">· {{ release.date }}</span>
        </a>
        <span v-else class="rp-pill rp-pill-brand">
          <span class="rp-dot" />
          最新正式版
        </span>
        <span class="rp-pill">Windows 10 / 11 (64 位)</span>
        <span class="rp-pill">GPL-3.0 开源</span>
      </div>
    </section>

    <!-- Download Source Cards (平等双源，无硬推荐、无厚重底色) -->
    <section class="rp-dl-sources" aria-label="下载源">
      <article class="rp-source-card">
        <GlassSurface card except=".rp-source-card, .vp-nav" />
        <div class="rp-source-top">
          <div class="rp-source-icon">
            <VPIcon name="mdi:github" size="26px" />
          </div>
          <span class="rp-tag">官方发布源</span>
        </div>

        <h2 class="rp-source-name">
          GitHub Release
        </h2>
        <p class="rp-source-desc">
          项目官方发布渠道，第一时间同步最新版本，支持查阅完整更新日志与下载历史版本。
        </p>

        <div class="rp-source-file">
          <code>RocoPilot.Install.exe</code>
          <span>{{ release ? release.tag : 'Latest Release' }}</span>
        </div>

        <div class="rp-source-actions">
          <a class="rp-btn rp-btn-download" :href="githubDownloadUrl">
            <GlassSurface tinted trigger=".rp-btn" />
            <VPIcon name="lucide:download" size="17px" />
            从 GitHub 下载
          </a>
          <a
            class="rp-link-subtle"
            :href="githubReleasesUrl"
            target="_blank"
            rel="noopener noreferrer"
          >
            <span>查看全部版本与更新日志</span>
            <VPIcon class="rp-link-arrow" name="lucide:arrow-right" size="14px" />
          </a>
        </div>
      </article>

      <article class="rp-source-card">
        <GlassSurface card except=".rp-source-card, .vp-nav" />
        <div class="rp-source-top">
          <div class="rp-source-icon">
            <VPIcon name="fluent-color:cloud-24" size="26px" />
          </div>
          <span class="rp-tag">国内直连分流</span>
        </div>

        <h2 class="rp-source-name">
          Cloudflare R2
        </h2>
        <p class="rp-source-desc">
          提供面向国内网络的免代理高速分流，适合未开启代理的用户直接下载；安装包与官方构建完全一致。
        </p>

        <div class="rp-source-file">
          <code>RocoPilot.Install.exe</code>
          <span>直连分流</span>
        </div>

        <div class="rp-source-actions">
          <a class="rp-btn rp-btn-download" :href="r2Url">
            <GlassSurface tinted trigger=".rp-btn" />
            <VPIcon name="lucide:download" size="17px" />
            从 Cloudflare R2 下载
          </a>
          <a class="rp-link-subtle" :href="installDocUrl">
            <span>查看安装与自动更新指南</span>
            <VPIcon class="rp-link-arrow" name="lucide:arrow-right" size="14px" />
          </a>
        </div>
      </article>
    </section>

    <div class="rp-dl-divider" aria-hidden="true" />

    <!-- 3-Step Getting Started -->
    <section class="rp-dl-section">
      <div class="rp-section-header">
        <h2 class="rp-section-heading">
          下载后三步上手
        </h2>
        <p class="rp-section-sub">
          安装完成后按需配置驱动，进入游戏即可开启实时辅助与日常清单。
        </p>
      </div>

      <div class="rp-steps-grid">
        <div class="rp-step-card">
          <span class="rp-step-num">01</span>
          <h3>运行安装并普通启动</h3>
          <p>
            双击安装包完成安装后，直接以<strong>普通用户身份</strong>启动 RocoPilot（勿勾选管理员运行，以免影响系统通知与拖放）。
          </p>
          <a class="rp-step-link" :href="installDocUrl">
            <span>查看安装指南</span>
            <VPIcon class="rp-link-arrow" name="lucide:arrow-right" size="14px" />
          </a>
        </div>

        <div class="rp-step-card">
          <span class="rp-step-num">02</span>
          <h3>按需安装输入驱动</h3>
          <p>
            仅使用奇遇计数或图鉴可跳过；如需自动战斗、花种传说挑战与每日清单，请安装 <code>Interception</code> 驱动并重启电脑。
          </p>
          <a class="rp-step-link" :href="driverDocUrl">
            <span>查看驱动配置</span>
            <VPIcon class="rp-link-arrow" name="lucide:arrow-right" size="14px" />
          </a>
        </div>

        <div class="rp-step-card">
          <span class="rp-step-num">03</span>
          <h3>进入游戏一键启动</h3>
          <p>
            打开游戏画面后，在应用「启动」页点击<strong>启动</strong>即可显示灵动岛与奇遇计数面板；后续支持应用内自动检查更新。
          </p>
          <a class="rp-step-link" :href="launchDocUrl">
            <span>查看启动说明</span>
            <VPIcon class="rp-link-arrow" name="lucide:arrow-right" size="14px" />
          </a>
        </div>
      </div>
    </section>
  </div>
</template>

<style scoped>
.rp-download {
  max-width: 980px;
  margin: 0 auto;
  padding: 44px 24px 80px;
}

/* Hero */
.rp-dl-hero {
  display: flex;
  flex-direction: column;
  align-items: center;
  text-align: center;
  margin-bottom: 36px;
}

.rp-dl-logo-wrap {
  display: flex;
  align-items: center;
  justify-content: center;
  width: 80px;
  height: 80px;
  margin-bottom: 18px;
  border-radius: 20px;
  background: var(--vp-c-bg-soft);
  border: 1px solid var(--vp-c-divider);
  box-shadow: 0 10px 28px -8px rgb(0 0 0 / 0.16);
}

.rp-dl-logo {
  width: 54px;
  height: 54px;
  object-fit: contain;
  margin: 0 !important;
  border: none !important;
  box-shadow: none !important;
}

.rp-dl-title {
  margin: 0 0 10px !important;
  padding: 0 !important;
  border: none !important;
  font-size: 34px;
  font-weight: 700;
  line-height: 1.22;
  letter-spacing: -0.02em;
  color: var(--vp-c-text-1);
}

.rp-dl-subtitle {
  margin: 0 0 18px;
  max-width: 540px;
  font-size: 15.5px;
  line-height: 1.65;
  color: var(--vp-c-text-2);
}

.rp-dl-meta-pills {
  display: flex;
  flex-wrap: wrap;
  justify-content: center;
  gap: 8px;
}

.rp-pill {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  padding: 4px 12px;
  border-radius: 999px;
  font-size: 13px;
  font-weight: 500;
  color: var(--vp-c-text-2);
  background: var(--vp-c-bg-soft);
  border: 1px solid var(--vp-c-divider);
  text-decoration: none !important;
  transition: border-color 0.2s ease, color 0.2s ease;
}

.rp-pill-brand {
  color: var(--vp-c-brand-1);
  background: var(--vp-c-brand-soft);
  border-color: transparent;
}

a.rp-pill-brand:hover {
  border-color: color-mix(in srgb, var(--vp-c-brand-1) 40%, transparent);
}

.rp-pill-dim {
  opacity: 0.78;
}

.rp-dot {
  width: 6px;
  height: 6px;
  border-radius: 50%;
  background: var(--vp-c-brand-1);
}

/* Source Cards */
.rp-dl-sources {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 20px;
}

.rp-source-card {
  display: flex;
  flex-direction: column;
  padding: 26px;
  border-radius: 16px;
  background: var(--vp-c-bg-soft);
  border: 1px solid var(--vp-c-divider);
  transition: border-color 0.25s ease, transform 0.25s ease, box-shadow 0.25s ease;
}

.rp-source-card:hover {
  border-color: color-mix(in srgb, var(--vp-c-brand-1) 42%, var(--vp-c-divider));
  transform: translateY(-2px);
  box-shadow: 0 16px 36px -12px rgb(0 0 0 / 0.20);
}

.rp-source-top {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  margin-bottom: 18px;
}

.rp-source-icon {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 44px;
  height: 44px;
  border-radius: 12px;
  background: var(--vp-c-bg);
  border: 1px solid var(--vp-c-divider);
  color: var(--vp-c-text-1);
}

.rp-tag {
  padding: 4px 11px;
  border-radius: 999px;
  font-size: 12px;
  font-weight: 500;
  color: var(--vp-c-text-2);
  background: var(--vp-c-bg);
  border: 1px solid var(--vp-c-divider);
}

.rp-source-name {
  margin: 0 0 8px !important;
  padding: 0 !important;
  border: none !important;
  font-size: 20px;
  font-weight: 700;
  line-height: 1.3;
  color: var(--vp-c-text-1);
}

.rp-source-desc {
  margin: 0 0 18px;
  font-size: 14px;
  line-height: 1.65;
  color: var(--vp-c-text-2);
  flex: 1;
}

.rp-source-file {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
  padding: 10px 14px;
  margin-bottom: 18px;
  border-radius: 10px;
  background: var(--vp-c-bg);
  border: 1px solid var(--vp-c-divider);
  font-size: 13px;
  color: var(--vp-c-text-3);
}

.rp-source-file code {
  font-size: 13px;
  font-weight: 600;
  color: var(--vp-c-text-1);
  background: transparent !important;
  padding: 0 !important;
}

.rp-source-actions {
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.rp-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 8px;
  width: 100%;
  padding: 11px 20px;
  border-radius: 10px;
  font-size: 14.5px;
  font-weight: 600;
  text-decoration: none !important;
  transition: transform 0.2s ease, background-color 0.2s ease, border-color 0.2s ease, box-shadow 0.2s ease;
}

.rp-btn-download {
  color: var(--vp-button-brand-text) !important;
  background: var(--vp-button-brand-bg);
  border: 1px solid transparent;
}

.rp-btn-download:hover {
  background: var(--vp-button-brand-hover-bg);
  transform: translateY(-1px);
  box-shadow: 0 8px 20px -4px var(--vp-c-brand-soft);
}

.rp-link-subtle {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 5px;
  font-size: 13px;
  font-weight: 500;
  color: var(--vp-c-text-2) !important;
  text-decoration: none !important;
  transition: color 0.2s ease;
}

.rp-link-subtle:hover {
  color: var(--vp-c-brand-1) !important;
}

.rp-link-arrow {
  transition: transform 0.2s ease;
}

.rp-link-subtle:hover .rp-link-arrow,
.rp-step-link:hover .rp-link-arrow {
  transform: translateX(3px);
}

/* Divider */
.rp-dl-divider {
  height: 1px;
  margin: 48px 0 40px;
  background: linear-gradient(
    90deg,
    transparent 0%,
    var(--vp-c-divider) 18%,
    var(--vp-c-divider) 82%,
    transparent 100%
  );
}

/* Steps */
.rp-section-header {
  margin-bottom: 22px;
}

.rp-section-heading {
  margin: 0 0 6px !important;
  padding: 0 !important;
  border: none !important;
  font-size: 20px;
  font-weight: 700;
  color: var(--vp-c-text-1);
}

.rp-section-sub {
  margin: 0;
  font-size: 14px;
  color: var(--vp-c-text-2);
}

.rp-steps-grid {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  gap: 16px;
}

.rp-step-card {
  display: flex;
  flex-direction: column;
  padding: 22px;
  border-radius: 14px;
  background: var(--vp-c-bg-soft);
  border: 1px solid var(--vp-c-divider);
  transition: border-color 0.25s ease;
}

.rp-step-card:hover {
  border-color: color-mix(in srgb, var(--vp-c-brand-1) 36%, var(--vp-c-divider));
}

.rp-step-num {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 30px;
  height: 24px;
  margin-bottom: 12px;
  border-radius: 7px;
  font-size: 12px;
  font-weight: 700;
  letter-spacing: 0.04em;
  color: var(--vp-c-brand-1);
  background: var(--vp-c-brand-soft);
}

.rp-step-card h3 {
  margin: 0 0 8px !important;
  font-size: 15.5px;
  font-weight: 600;
  color: var(--vp-c-text-1);
}

.rp-step-card p {
  margin: 0 0 16px;
  font-size: 13.5px;
  line-height: 1.65;
  color: var(--vp-c-text-2);
  flex: 1;
}

.rp-step-link {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  width: fit-content;
  font-size: 13.5px;
  font-weight: 600;
  color: var(--vp-c-brand-1) !important;
  text-decoration: none !important;
  transition: color 0.2s ease;
}

.rp-step-link:hover {
  color: var(--vp-c-brand-2) !important;
}

@media (max-width: 820px) {
  .rp-dl-sources,
  .rp-steps-grid {
    grid-template-columns: 1fr;
  }
}

@media (max-width: 520px) {
  .rp-download {
    padding: 28px 16px 56px;
  }

  .rp-dl-title {
    font-size: 28px;
  }
}

@media (prefers-reduced-motion: reduce) {
  .rp-source-card,
  .rp-btn,
  .rp-link-arrow {
    transition: none;
  }

  .rp-source-card:hover,
  .rp-btn-download:hover {
    transform: none;
  }
}
</style>

<style>
.rp-download a {
  text-decoration: none !important;
}

[data-theme="dark"] .rp-download .rp-btn-download {
  color: #0b1620 !important;
}
</style>
