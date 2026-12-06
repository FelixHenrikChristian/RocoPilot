import { defineClientConfig } from 'vuepress/client'
import DownloadCenter from './components/DownloadCenter.vue'
import HomeIslandHero from './components/HomeIslandHero.vue'
import './styles/index.css'

export default defineClientConfig({
  enhance({ app }) {
    app.component('DownloadCenter', DownloadCenter)
    app.component('HomeIslandHero', HomeIslandHero)
  },
})
