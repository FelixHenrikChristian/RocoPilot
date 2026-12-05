import { sidebar } from 'vuepress-theme-hope'

export default sidebar({
  '/document/': [
    {
      text: '快速上手',
      icon: 'rocket',
      collapsible: true,
      children: [
        { text: '项目介绍', link: '/document/', icon: 'compass' },
        { text: '安装指南', link: 'guide/install', icon: 'download' },
        { text: '驱动配置', link: 'guide/driver', icon: 'microchip' }
      ]
    },
    {
      text: '启动控制',
      icon: 'play',
      prefix: 'launch/',
      collapsible: true,
      children: [
        { text: '启动任务', link: 'task', icon: 'play' },
        { text: '信息遮罩', link: 'overlay', icon: 'window-restore' }
      ]
    },
    {
      text: '实时任务',
      icon: 'clock',
      prefix: 'realtime/',
      collapsible: true,
      children: [
        { text: '奇遇计数', link: 'encounter', icon: 'chart-column' },
        {
          text: '自动战斗',
          icon: 'bolt',
          prefix: 'auto-battle/',
          collapsible: true,
          children: [
            { text: '战斗配置', link: 'config', icon: 'sliders' },
            { text: '捕捉筛选', link: 'capture-filter', icon: 'filter' }
          ]
        }
      ]
    },
    {
      text: '独立任务',
      icon: 'list-ul',
      prefix: 'tasks/',
      collapsible: true,
      children: [
        { text: '花种挑战', link: 'flower-seed', icon: 'seedling' },
        { text: '传说精灵', link: 'legendary', icon: 'star' }
      ]
    },
    {
      text: '每日清单',
      icon: 'list-check',
      prefix: 'daily/',
      collapsible: true,
      children: [
        { text: '清单说明', link: '/document/daily/', icon: 'list-check' },
        { text: '邮件领取', link: 'mail', icon: 'envelope' },
        { text: '花种挑战', link: 'flower-seed', icon: 'seedling' },
        { text: '传说精灵', link: 'legendary', icon: 'star' },
        { text: '体力合成', link: 'stamina-crafting', icon: 'flask' },
        { text: '自动种菜', link: 'gardening', icon: 'leaf' },
        { text: '自动出售', link: 'crop-sale', icon: 'coins' },
        { text: '晚风小憩', link: 'evening-rest', icon: 'moon' },
        { text: '通行证奖励', link: 'battle-pass', icon: 'award' }
      ]
    },
    {
      text: '统计管理',
      icon: 'chart-line',
      prefix: 'statistics/',
      collapsible: true,
      children: [
        { text: '账号记录', link: 'records', icon: 'id-card' },
        { text: '赛季归档', link: 'season-archive', icon: 'box-archive' },
        { text: '云端同步', link: 'cloud-sync', icon: 'cloud' }
      ]
    },
    {
      text: '辅助功能',
      icon: 'toolbox',
      prefix: 'tools/',
      collapsible: true,
      children: [
        { text: '热键绑定', link: 'hotkeys', icon: 'keyboard' },
        { text: '系统通知', link: 'notifications', icon: 'bell' },
        { text: '日志诊断', link: 'logs', icon: 'file-lines' },
        { text: '应用设置', link: 'settings', icon: 'gear' }
      ]
    },
    {
      text: '帮助参考',
      icon: 'circle-question',
      prefix: 'reference/',
      collapsible: true,
      children: [
        { text: '常见问题', link: 'faq', icon: 'circle-question' },
        { text: '名词解释', link: 'glossary', icon: 'book-bookmark' }
      ]
    }
  ]
})
