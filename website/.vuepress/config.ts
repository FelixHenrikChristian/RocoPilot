import { defineUserConfig } from 'vuepress'
import { viteBundler } from '@vuepress/bundler-vite'
import theme from './theme.js'

export default defineUserConfig({
  base: '/RocoPilot/',
  lang: 'zh-CN',
  title: 'RocoPilot',
  description: '面向《洛克王国：世界》的 Windows 桌面辅助工具，支持自动战斗、奇遇与异色统计、花种与传说精灵挑战及每日清单。',
  head: [['link', { rel: 'icon', href: '/RocoPilot/logo.png' }]],
  bundler: viteBundler({
    viteOptions: {
      ssr: {
        noExternal: [/^@vuepress\//, /^vuepress-/]
      }
    }
  }),
  theme
})
