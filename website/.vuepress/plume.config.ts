import { defineThemeConfig } from 'vuepress-theme-plume'
import collections from './collections'
import navbar from './navbar'

export default defineThemeConfig({
  logo: '/logo.png',

  navbar,
  collections,

  social: [
    { icon: 'github', link: 'https://github.com/FelixHenrikChristian/RocoPilot' },
  ],

  readerPreferences: {
    readAid: 'left',
    storagePrefix: 'rocopilot',
  },

  footer: {
    message: 'Released under the GPL-3.0 License.',
    copyright: 'Copyright © 2026-present Felix Henrik Christian',
  },
})
