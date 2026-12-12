import { fileURLToPath } from 'node:url'
import { viteBundler } from '@vuepress/bundler-vite'
import { redirectPlugin } from '@vuepress/plugin-redirect'
import { defineUserConfig } from 'vuepress'
import { plumeTheme } from 'vuepress-theme-plume'

export default defineUserConfig({
  base: '/RocoPilot/',
  lang: 'zh-CN',
  title: 'RocoPilot',
  description: '面向《洛克王国：世界》的 Windows 桌面辅助工具，支持自动战斗、奇遇与异色统计、花种与传说精灵挑战及每日清单。',
  head: [['link', { rel: 'icon', href: '/RocoPilot/logo.png' }]],

  alias: {
    '@theme/Nav/VPNavBarMenu.vue': fileURLToPath(new URL('./components/NavBarMenu.vue', import.meta.url)),
    '@theme/VPSwitchAppearance.vue': fileURLToPath(new URL('./components/SwitchAppearance.vue', import.meta.url)),
    '@theme/VPReaderSettings.vue': fileURLToPath(new URL('./components/ReaderSettings.vue', import.meta.url)),
    '@theme/VPReadAid.vue': fileURLToPath(new URL('./components/ReadAid.vue', import.meta.url)),
  },

  bundler: viteBundler({
    viteOptions: {
      ssr: {
        noExternal: [/^@vuepress\//, /^vuepress-/],
      },
    },
  }),

  plugins: [
    redirectPlugin(),
  ],

  theme: plumeTheme({
    hostname: 'https://felixhenrikchristian.github.io',
    docsRepo: 'https://github.com/FelixHenrikChristian/RocoPilot',
    docsBranch: 'master',
    docsDir: 'website',
    autoFrontmatter: false,
    readingTime: false,
    markdown: {
      collapse: true,
      annotation: true,
    },
  }),
})
