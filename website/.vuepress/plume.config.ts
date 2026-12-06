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

  readerPreferences: {
    readAid: 'left',
    storagePrefix: 'rocopilot',
    brand: {
      presets: [
        {
          name: 'amber',
          label: '暖金',
          color: '#d9892b',
          tokens: {
            'vp-c-brand-1': '#b46212',
            'vp-c-brand-2': '#cf7a24',
            'vp-c-brand-3': '#e49b46',
            'vp-c-brand-soft': 'rgb(217 137 43 / 0.16)',
            'vp-read-aid-line-color': '#cf7a24',
            'vp-read-aid-mask-color': 'rgb(217 137 43 / 0.09)',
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
