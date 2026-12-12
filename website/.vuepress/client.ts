import { h } from 'vue'
import { defineClientConfig } from 'vuepress/client'
import { Layout } from 'vuepress-theme-plume/client'
import DocAsideLinks from './components/DocAsideLinks.vue'
import DownloadCenter from './components/DownloadCenter.vue'
import HomeIslandHero from './components/HomeIslandHero.vue'
import HomeShowcase from './components/HomeShowcase.vue'
import { provideLiquidGlass } from './liquidGlass'
import './styles/index.css'
import './styles/glass.css'

export default defineClientConfig({
  setup() {
    provideLiquidGlass()
  },
  enhance({ app }) {
    app.component('DownloadCenter', DownloadCenter)
    app.component('HomeIslandHero', HomeIslandHero)
    app.component('HomeShowcase', HomeShowcase)
  },
  layouts: {
    Layout: () => h(Layout, null, {
      'aside-outline-after': () => h(DocAsideLinks),
    }),
  },
})
