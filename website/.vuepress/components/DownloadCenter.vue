<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { withBase } from 'vuepress/client'

interface ReleaseInfo {
  tag: string
  date: string
  url: string
}

const r2Url = 'https://pub-749777b9646245b7bc1b15efee2b9b24.r2.dev/RocoPilot-Setup.exe'
const githubDownloadUrl = 'https://github.com/FelixHenrikChristian/RocoPilot/releases/latest/download/RocoPilot-Setup.exe'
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
        <div class="rp-dl-logo-glow" aria-hidden="true" />
        <img class="rp-dl-logo" :src="logoSrc" alt="RocoPilot" width="76" height="76">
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

    <!-- Download Source Cards -->
    <section class="rp-dl-sources" aria-label="下载源">
      <article class="rp-source-card rp-source-primary">
        <div class="rp-source-top">
          <div class="rp-source-icon rp-source-icon-r2">
            <VPIcon name="fluent-color:cloud-24" size="28px" />
          </div>
          <span class="rp-tag rp-tag-rec">推荐 · 国内直连</span>
        </div>

        <h2 class="rp-source-name">
          Cloudflare R2 镜像源
        </h2>
        <p class="rp-source-desc">
          适合国内网络环境直接高速下载，无需代理。安装包与 GitHub Release 官方构建完全一致。
        </p>

        <div class="rp-source-file">
          <code>RocoPilot-Setup.exe</code>
          <span>Windows 安装包</span>
        </div>

        <div class="rp-source-actions">
          <a class="rp-btn rp-btn-primary" :href="r2Url">
            <VPIcon name="lucide:download" size="18px" />
            立即下载安装包
          </a>
          <a class="rp-link-subtle" :href="installDocUrl">
            查看安装与自动更新指南 →
          </a>
        </div>
      </article>

      <article class="rp-source-card">
        <div class="rp-source-top">
          <div class="rp-source-icon rp-source-icon-gh">
            <VPIcon name="mdi:github" size="28px" />
          </div>
          <span class="rp-tag">官方源 · 含历史版本</span>
        </div>

        <h2 class="rp-source-name">
          GitHub Release
        </h2>
        <p class="rp-source-desc">
          项目官方标准发布渠道，可同步查阅每个版本的完整更新日志或按需下载历史版本。
        </p>

        <div class="rp-source-file">
          <code>RocoPilot-Setup.exe</code>
          <span>GitHub Latest Release</span>
        </div>

        <div class="rp-source-actions">
          <a class="rp-btn rp-btn-secondary" :href="githubDownloadUrl">
            <VPIcon name="lucide:download" size="18px" />
            从 GitHub 下载
          </a>
          <a
            class="rp-link-subtle"
            :href="githubReleasesUrl"
            target="_blank"
            rel="noopener noreferrer"
          >
            查看全部版本与更新日志 →
          </a>
        </div>
      </article>
    </section>

    <!-- 3-Step Getting Started -->
    <section class="rp-dl-section">
      <h2 class="rp-section-heading">
        下载后三步上手
      </h2>
      <div class="rp-steps-grid">
        <div class="rp-step-card">
          <div class="rp-step-num">
            01
          </div>
          <h3>运行安装并普通启动</h3>
          <p>
            双击安装包完成安装后，直接以<strong>普通用户身份</strong>启动 RocoPilot（勿勾选管理员运行，以免影响系统通知与拖放）。
          </p>
          <a class="rp-step-link" :href="installDocUrl">查看安装指南 →</a>
        </div>

        <div class="rp-step-card">
          <div class="rp-step-num">
            02
          </div>
          <h3>按需安装输入驱动</h3>
          <p>
            仅使用奇遇计数或图鉴可跳过；如需自动战斗、花种传说挑战与每日清单，请安装 <code>Interception</code> 驱动并重启电脑。
          </p>
          <a class="rp-step-link" :href="driverDocUrl">查看驱动配置 →</a>
        </div>

        <div class="rp-step-card">
          <div class="rp-step-num">
            03
          </div>
          <h3>进入游戏一键启动</h3>
          <p>
            打开游戏画面后，在应用「启动」页点击<strong>启动</strong>即可显示灵动岛与奇遇计数面板；后续支持应用内自动检查更新。
          </p>
          <a class="rp-step-link" :href="launchDocUrl">查看启动说明 →</a>
        </div>
      </div>
    </section>

    <!-- System Requirements Strip -->
    <section class="rp-dl-specs" aria-label="运行环境要求">
      <div class="rp-spec-item">
        <span class="rp-spec-label">操作系统</span>
        <strong class="rp-spec-value">Windows 10 (1809+) / 11 · x64</strong>
      </div>
      <div class="rp-spec-item">
        <span class="rp-spec-label">游戏分辨率</span>
        <strong class="rp-spec-value">16:9 或 4:3（每日与挑战推荐 16:9）</strong>
      </div>
      <div class="rp-spec-item">
        <span class="rp-spec-label">运行权限</span>
        <strong class="rp-spec-value">普通用户身份（自动按需提权热键）</strong>
      </div>
      <div class="rp-spec-item">
        <span class="rp-spec-label">升级方式</span>
        <strong class="rp-spec-value">应用内自动检查更新 / 安装包覆盖</strong>
      </div>
    </section>
  </div>
</template>

<style scoped>
.rp-download {
  max-width: 980px;
  margin: 0 auto;
  padding: 40px 24px 72px;
}

/* Hero */
.rp-dl-hero {
  display: flex;
  flex-direction: column;
  align-items: center;
  text-align: center;
  margin-bottom: 40px;
}

.rp-dl-logo-wrap {
  position: relative;
  display: flex;
  align-items: center;
  justify-content: center;
  width: 96px;
  height: 96px;
  margin-bottom: 20px;
  border-radius: 24px;
  background: var(--vp-c-bg-soft);
  border: 1px solid var(--vp-c-divider);
  box-shadow: 0 12px 32px rgb(0 0 0 / 0.12);
}

.rp-dl-logo-glow {
  position: absolute;
  inset: -16px;
  z-index: -1;
  border-radius: 50%;
  background: radial-gradient(circle, rgb(66 200 232 / 0.32) 0%, rgb(140 120 255 / 0.16) 52%, transparent 74%);
  filter: blur(22px);
}

.rp-dl-logo {
  width: 64px;
  height: 64px;
  object-fit: contain;
  margin: 0 !important;
  border: none !important;
  box-shadow: none !important;
}

.rp-dl-title {
  margin: 0 0 12px !important;
  padding: 0 !important;
  border: none !important;
  font-size: 36px;
  font-weight: 700;
  line-height: 1.2;
  letter-spacing: -0.02em;
  color: var(--vp-c-text-1);
}

.rp-dl-subtitle {
  margin: 0 0 20px;
  max-width: 560px;
  font-size: 16px;
  line-height: 1.6;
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
}

.rp-pill-brand {
  color: var(--vp-c-brand-1);
  background: var(--vp-c-brand-soft);
  border-color: transparent;
}

.rp-pill-dim {
  opacity: 0.78;
}

.rp-dot {
  width: 7px;
  height: 7px;
  border-radius: 50%;
  background: var(--vp-c-brand-1);
}

/* Source Cards */
.rp-dl-sources {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 20px;
  margin-bottom: 48px;
}

.rp-source-card {
  display: flex;
  flex-direction: column;
  padding: 28px;
  border-radius: 16px;
  background: var(--vp-c-bg-soft);
  border: 1px solid var(--vp-c-divider);
  transition: border-color 0.25s ease, transform 0.25s ease, box-shadow 0.25s ease;
}

.rp-source-card:hover {
  border-color: var(--vp-c-brand-1);
  transform: translateY(-2px);
  box-shadow: 0 14px 36px rgb(0 0 0 / 0.14);
}

.rp-source-primary {
  background: linear-gradient(155deg, var(--vp-c-brand-soft) 0%, var(--vp-c-bg-soft) 56%);
  border-color: var(--vp-c-brand-2);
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
  width: 48px;
  height: 48px;
  border-radius: 12px;
  background: var(--vp-c-bg);
  border: 1px solid var(--vp-c-divider);
  color: var(--vp-c-text-1);
}

.rp-tag {
  padding: 4px 10px;
  border-radius: 999px;
  font-size: 12px;
  font-weight: 600;
  color: var(--vp-c-text-2);
  background: var(--vp-c-bg);
  border: 1px solid var(--vp-c-divider);
}

.rp-tag-rec {
  color: var(--vp-c-brand-1);
  background: var(--vp-c-brand-soft);
  border-color: transparent;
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
  margin-bottom: 20px;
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
  gap: 10px;
}

.rp-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 8px;
  width: 100%;
  padding: 12px 20px;
  border-radius: 10px;
  font-size: 15px;
  font-weight: 600;
  text-decoration: none !important;
  transition: opacity 0.2s ease, background-color 0.2s ease, border-color 0.2s ease;
}

.rp-btn-primary {
  color: var(--vp-button-brand-text) !important;
  background: var(--vp-button-brand-bg);
  border: 1px solid var(--vp-button-brand-border);
}

.rp-btn-primary:hover {
  background: var(--vp-button-brand-hover-bg);
  border-color: var(--vp-button-brand-hover-border);
}

.rp-btn-secondary {
  color: var(--vp-button-alt-text) !important;
  background: var(--vp-button-alt-bg);
  border: 1px solid var(--vp-c-divider);
}

.rp-btn-secondary:hover {
  background: var(--vp-button-alt-hover-bg);
  border-color: var(--vp-c-brand-1);
}

.rp-link-subtle {
  text-align: center;
  font-size: 13px;
  font-weight: 500;
  color: var(--vp-c-text-2) !important;
  text-decoration: none !important;
  transition: color 0.2s ease;
}

.rp-link-subtle:hover {
  color: var(--vp-c-brand-1) !important;
}

/* Steps */
.rp-dl-section {
  margin-bottom: 36px;
}

.rp-section-heading {
  margin: 0 0 18px !important;
  padding: 0 !important;
  border: none !important;
  font-size: 20px;
  font-weight: 700;
  color: var(--vp-c-text-1);
}

.rp-steps-grid {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  gap: 16px;
}

.rp-step-card {
  display: flex;
  flex-direction: column;
  padding: 20px;
  border-radius: 14px;
  background: var(--vp-c-bg-soft);
  border: 1px solid var(--vp-c-divider);
}

.rp-step-num {
  font-size: 12px;
  font-weight: 700;
  letter-spacing: 0.08em;
  color: var(--vp-c-brand-1);
  margin-bottom: 8px;
}

.rp-step-card h3 {
  margin: 0 0 8px !important;
  font-size: 16px;
  font-weight: 600;
  color: var(--vp-c-text-1);
}

.rp-step-card p {
  margin: 0 0 14px;
  font-size: 13.5px;
  line-height: 1.65;
  color: var(--vp-c-text-2);
  flex: 1;
}

.rp-step-link {
  font-size: 13.5px;
  font-weight: 600;
  color: var(--vp-c-brand-1) !important;
  text-decoration: none !important;
}

.rp-step-link:hover {
  text-decoration: underline !important;
}

/* Specs Strip */
.rp-dl-specs {
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  gap: 12px;
  padding: 18px 22px;
  border-radius: 14px;
  background: var(--vp-c-bg-soft);
  border: 1px solid var(--vp-c-divider);
}

.rp-spec-item {
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.rp-spec-label {
  font-size: 12px;
  color: var(--vp-c-text-3);
}

.rp-spec-value {
  font-size: 13.5px;
  font-weight: 600;
  color: var(--vp-c-text-1);
  line-height: 1.45;
}

@media (max-width: 820px) {
  .rp-dl-sources,
  .rp-steps-grid {
    grid-template-columns: 1fr;
  }

  .rp-dl-specs {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }
}

@media (max-width: 520px) {
  .rp-download {
    padding: 28px 16px 56px;
  }

  .rp-dl-title {
    font-size: 28px;
  }

  .rp-dl-specs {
    grid-template-columns: 1fr;
  }
}
</style>

<style>
[data-theme="dark"] .rp-download .rp-btn-primary {
  color: #0b1620 !important;
}
</style>
