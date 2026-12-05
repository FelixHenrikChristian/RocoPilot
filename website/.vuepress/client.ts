import { defineClientConfig } from 'vuepress/client'
import DownloadCenter from './components/DownloadCenter.vue'
import './styles/index.css'

export default defineClientConfig({
  enhance({ app }) {
    app.component('DownloadCenter', DownloadCenter)
  },
})
