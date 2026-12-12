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

  linkPreview: {
    selector: '.vp-doc a[href]:not(.vp-link-card a)',
    showTags: false,
    showUpdatedTime: false,
    exclude: ['/download/**'],
  },

  readerBrandText: '主题色',
  readerBrandDefaultText: '暖金',

  readerPreferences: {
    readAid: 'left',
    storagePrefix: 'rocopilot',
    brand: {
      presets: [
        {
          name: 'turquoise',
          label: '青岚',
          color: 'var(--vp-c-turquoise-2)',
        },
      ],
    },
  },

  footer: {
    message: 'Released under the GPL-3.0 License.',
    copyright: 'Copyright © 2026-present Felix Henrik Christian',
  },
})
