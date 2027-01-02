---
pageLayout: home
title: 首页
signDown: true
config:
  - type: HomeIslandHero
    full: true
    hero:
      name: RocoPilot
      text: 让冒险更轻松
      tagline: 《洛克王国：世界》桌面辅助工具，支持自动战斗、剧情跳过、奇遇统计与每日清单。
      image:
        light: /hero-island-light.png
        dark: /hero-island-dark.png
        alt: RocoPilot 浮空童话岛
      actions:
        - theme: brand
          text: 下载安装
          link: /download/
          icon: lucide:download
        - theme: alt
          text: 使用文档
          link: /document/
          icon: lucide:book-open
  - type: features
    features:
      - title: 自动战斗
        icon: fluent-color:bot-sparkle-24
        details: 多套技能顺序与自定义动作，自定义奇遇解除操作，支持血脉与精灵名单捕捉筛选。
        link: /document/realtime/auto-battle/
      - title: 奇遇计数
        icon: fluent-color:data-trending-24
        details: 按 UID 和赛季统计奇遇，异色暂停保护并人工确认，支持赛季归档、图鉴同步与进化链查询。
        link: /document/realtime/encounter.html
      - title: 花种挑战
        icon: fluent-color:reward-24
        details: 扫描花种并选择目标，自动连续挑战与捕捉，支持优先使用凝练印记与跳过传送。
        link: /document/tasks/flower-seed.html
      - title: 传说精灵
        icon: fluent-color:trophy-24
        details: 选择目标、难度、次数和印记策略，自动挑战与捕捉，支持从游戏刷新可选名单。
        link: /document/tasks/legendary.html
      - title: 每日清单
        icon: fluent-color:clipboard-text-edit-24
        details: 按需勾选并拖动排序，可在花种挑战前检查稀兽花种，发现异色时立即提醒。
        link: /document/daily/
      - title: 信息遮罩
        icon: fluent-color:apps-24
        details: 悬浮展示灵动岛与奇遇计数面板，支持经典黑曜石与液态玻璃材质切换、透明度调节、锁定及一键重置。
        link: /document/launch/overlay.html
      - title: 自动跳过
        icon: fluent-color:chat-more-24
        details: 跳过剧情、推进对话与旁白，自动选择带对话气泡的第一项并关闭奖励弹窗。无需开启自动战斗。
        link: /document/realtime/auto-skip.html
      - title: 系统通知
        icon: fluent-color:alert-24
        details: 接收每日汇总、任务出错、软件公告、新兑换码与实时异色原图提醒，支持独立控制提示音。
        link: /document/tools/notifications.html
      - title: 热键绑定
        icon: fluent-color:wrench-24
        details: 在游戏前台快捷触发游戏截图，以及切换信息遮罩、奇遇计数和自动战斗。
        link: /document/tools/hotkeys.html
      - title: 日志诊断
        icon: fluent-color:document-text-24
        details: 在独立日志页按级别筛选、搜索与导出本次记录，同时按天归档运行与调试日志。
        link: /document/tools/logs.html
      - title: 云端同步
        icon: fluent-color:cloud-24
        details: 通过 Cloudflare R2 跨设备同步账号统计，支持账号级冲突核对与数据导入导出。
        link: /document/statistics/cloud-sync.html
      - title: 自动更新
        icon: fluent-color:arrow-sync-24
        details: 启动自动检查新版本，可通过内置更新器或安装包快速升级应用。
        link: /document/guide/install.html
  - type: HomeShowcase
    items:
      - badge: 实时陪伴
        title: 实时辅助与信息遮罩
        description: 启动后不切出游戏即可掌握战斗进度、奇遇统计与异色保护提醒。
        image: /screenshots/app/launch-overview.png
        link: /document/launch/overlay.html
        linkText: 了解信息遮罩与实时辅助
        highlights:
          - icon: lucide:layers
            title: 灵动岛与奇遇计数面板
            description: 灵动岛显示战斗操作和异色保护提示，奇遇解除后每回合附上血脉。回到大世界时，灵动岛和右侧面板同步显示最新奇遇次数。
          - icon: lucide:zap
            title: 多套自动战斗配置
            description: 自由编排技能顺序、自定义动作、奇遇解除操作，以及血脉和精灵名单捕捉筛选。
      - badge: 数据管理
        title: 多账号统计与云端同步
        description: 按游戏 UID 和赛季分开记录，避免换号串账与赛季交替数据混乱。
        image: /screenshots/app/statistics-overview.png
        reverse: true
        link: /document/statistics/records.html
        linkText: 查看统计记录与云同步
        highlights:
          - icon: lucide:sparkles
            title: 异色保护与人工确认
            description: 识别到异色时自动暂停并附带原图提醒。可立即核对，也可稍后处理，确认后才计入统计。
          - icon: lucide:cloud
            title: Cloudflare R2 跨设备同步
            description: 支持账号级冲突核对、数据导入导出与新赛季暂存归档。
      - badge: 一键日常
        title: 每日清单串行执行
        description: 勾选需要的每日项并拖动调整顺序，一键自动按序跑完。
        image: /screenshots/app/daily-overview.png
        link: /document/daily/
        linkText: 查看每日清单说明
        highlights:
          - icon: lucide:list-checks
            title: 按顺序完成日常
            description: 默认前三项为「邮件领取 → 检查花种 → 花种挑战」，还可安排传说精灵挑战、体力合成、种菜、出售、晚风小憩和通行证领奖。
          - icon: lucide:bell
            title: 异色提醒与每日汇总
            description: 在稀兽花种首屏发现异色时立即发送 Windows 通知，清单结束后可在日志中查看每项结果。
---
