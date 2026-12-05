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
