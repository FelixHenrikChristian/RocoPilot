import { defineNavbarConfig } from 'vuepress-theme-plume'

export default defineNavbarConfig([
  { text: '首页', link: '/', icon: 'lucide:house' },
  { text: '文档', link: '/document/', icon: 'lucide:book-open', activeMatch: '^/document/' },
  { text: '下载', link: '/download/', icon: 'lucide:download', activeMatch: '^/download/' },
])
