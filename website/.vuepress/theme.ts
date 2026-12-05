import { hopeTheme } from 'vuepress-theme-hope'
import navbar from './navbar.js'
import sidebar from './sidebar.js'

export default hopeTheme({
  hostname: 'https://felixhenrikchristian.github.io',
  author: {
    name: 'Felix Henrik Christian',
    url: 'https://github.com/FelixHenrikChristian'
  },

  logo: '/logo.png',
  repo: 'FelixHenrikChristian/RocoPilot',
  docsDir: 'website',
  docsBranch: 'master',

  navbar,
  sidebar,

  displayFooter: true,
  footer: 'Released under the GPL-3.0 License.',
  copyright: 'Copyright © 2026-present Felix Henrik Christian',

  pageInfo: false,
  editLink: false,
  contributors: false,
  lastUpdated: false,

  markdown: {
    align: true,
    alert: true,
    figure: true,
    hint: true,
    imgLazyload: true,
    imgSize: true,
    tabs: true,
    tasklist: true
  },

  plugins: {
    // 临时关闭：规避 VuePress 2.0.0-rc.32 的 ScrollRestoration 与 active-header-links 中文锚点联动导致的页面上下反复跳动；待上游修复后恢复
    activeHeaderLinks: false,
    components: {
      components: ['Badge', 'VPCard']
    },
    icon: {
      assets: 'fontawesome'
    },
    slimsearch: {
      indexContent: true
    }
  }
})
