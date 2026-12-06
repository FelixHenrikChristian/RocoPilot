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

  readerBrandText: '主题色',
  readerBrandDefaultText: '默认（暖金）',

  readerPreferences: {
    readAid: 'left',
    storagePrefix: 'rocopilot',
    brand: {
      presets: [
        {
          name: 'turquoise',
          label: '青蓝',
          color: '#5086a1',
          tokens: {
            'vp-c-brand-1': '#3f7189',
            'vp-c-brand-2': '#6aa1b7',
            'vp-c-brand-3': '#8cccd5',
            'vp-c-brand-soft': 'rgb(131 208 218 / 0.314)',
          },
        },
      ],
    },
  },

  footer: {
    message: 'Released under the GPL-3.0 License.',
    copyright: 'Copyright © 2026-present Felix Henrik Christian',
  },
})
