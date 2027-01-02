import { defineCollection, defineCollections } from 'vuepress-theme-plume'

const docCollection = defineCollection({
  type: 'doc',
  dir: 'document',
  title: '使用文档',
  linkPrefix: '/document/',
  sidebar: [
    {
      text: '快速上手',
      icon: 'lucide:rocket',
      collapsed: false,
      items: [
        { text: '项目介绍', link: '/document/' },
        { text: '安装指南', link: '/document/guide/install.html' },
        { text: '驱动配置', link: '/document/guide/driver.html' },
      ],
    },
    {
      text: '启动控制',
      icon: 'lucide:play',
      collapsed: false,
      items: [
        { text: '启动任务', link: '/document/launch/task.html' },
        { text: '信息遮罩', link: '/document/launch/overlay.html' },
        { text: '公告', link: '/document/launch/announcements.html' },
        { text: '兑换码', link: '/document/launch/redeem-codes.html' },
      ],
    },
    {
      text: '实时任务',
      icon: 'lucide:activity',
      collapsed: false,
      items: [
        { text: '奇遇计数', link: '/document/realtime/encounter.html' },
        {
          text: '自动战斗',
          link: '/document/realtime/auto-battle/',
          collapsed: false,
          items: [
            { text: '战斗配置', link: '/document/realtime/auto-battle/config.html' },
            { text: '捕捉筛选', link: '/document/realtime/auto-battle/capture-filter.html' },
          ],
        },
        { text: '自动跳过', link: '/document/realtime/auto-skip.html' },
      ],
    },
    {
      text: '独立任务',
      icon: 'lucide:swords',
      collapsed: false,
      items: [
        { text: '花种挑战', link: '/document/tasks/flower-seed.html' },
        { text: '传说精灵', link: '/document/tasks/legendary.html' },
        { text: '自动送球', link: '/document/tasks/gift-ball.html' },
      ],
    },
    {
      text: '每日清单',
      icon: 'lucide:list-checks',
      collapsed: false,
      items: [
        { text: '清单说明', link: '/document/daily/' },
        { text: '邮件领取', link: '/document/daily/mail.html' },
        { text: '检查花种', link: '/document/daily/flower-seed-check.html' },
        { text: '花种挑战', link: '/document/daily/flower-seed.html' },
        { text: '传说精灵', link: '/document/daily/legendary.html' },
        { text: '体力合成', link: '/document/daily/stamina-crafting.html' },
        { text: '自动种菜', link: '/document/daily/gardening.html' },
        { text: '自动出售', link: '/document/daily/crop-sale.html' },
        { text: '晚风小憩', link: '/document/daily/evening-rest.html' },
        { text: '通行证奖励', link: '/document/daily/battle-pass.html' },
      ],
    },
    {
      text: '统计管理',
      icon: 'lucide:bar-chart-3',
      collapsed: false,
      items: [
        { text: '账号记录', link: '/document/statistics/records.html' },
        { text: '赛季归档', link: '/document/statistics/season-archive.html' },
        { text: '云端同步', link: '/document/statistics/cloud-sync.html' },
      ],
    },
    {
      text: '辅助功能',
      icon: 'lucide:wrench',
      collapsed: false,
      items: [
        { text: '热键绑定', link: '/document/tools/hotkeys.html' },
        { text: '系统通知', link: '/document/tools/notifications.html' },
        { text: '日志诊断', link: '/document/tools/logs.html' },
        { text: '应用设置', link: '/document/tools/settings.html' },
      ],
    },
    {
      text: '帮助参考',
      icon: 'lucide:circle-help',
      collapsed: false,
      items: [
        { text: '常见问题', link: '/document/reference/faq.html' },
      ],
    },
  ],
})

export default defineCollections([docCollection])
