import fs from 'node:fs'
import path from 'node:path'

const args = process.argv.slice(2)
let outDir = ''
let mode = 'main'

for (let i = 0; i < args.length; i++) {
  if (args[i] === '--out' && args[i + 1]) {
    outDir = args[++i]
  } else if (args[i] === '--mode' && args[i + 1]) {
    mode = args[++i]
  }
}

if (!outDir) {
  console.error('Usage: node demo-settings.mjs --out <dir> [--mode main|pending-shiny]')
  process.exit(1)
}

fs.mkdirSync(outDir, { recursive: true })

// Values inside LocalSettings.json are JSON-serialized strings (Newtonsoft.Json).
// All IDs, UIDs, counts, and timestamps below are strictly synthetic demo data.
const autoBattle = {
  IsEnabled: false,
  RoundOrder: '1, 2, 3, 4, X',
  TurnSequence: '{skill}',
  ReleaseSequence: [
    { PresetId: '', IsCustom: false, SkillKey: '1', Name: '1', Sequence: '' },
    { PresetId: '', IsCustom: false, SkillKey: '2', Name: '2', Sequence: '' },
    { PresetId: '', IsCustom: false, SkillKey: '3', Name: '3', Sequence: '' },
    { PresetId: '', IsCustom: false, SkillKey: '4', Name: '4', Sequence: '' },
    { PresetId: '', IsCustom: false, SkillKey: 'X', Name: 'X', Sequence: '' },
  ],
  FlowerSeedReleaseSequence: [
    { PresetId: '', IsCustom: false, SkillKey: 'S', Name: 'S', Sequence: '' },
    { PresetId: '', IsCustom: false, SkillKey: '1', Name: '1', Sequence: '' },
    { PresetId: '', IsCustom: false, SkillKey: '2', Name: '2', Sequence: '' },
    { PresetId: '', IsCustom: false, SkillKey: '3', Name: '3', Sequence: '' },
  ],
  LegendaryReleaseSequence: [
    { PresetId: '', IsCustom: false, SkillKey: '1', Name: '1', Sequence: '' },
    { PresetId: '', IsCustom: false, SkillKey: '2', Name: '2', Sequence: '' },
    { PresetId: '', IsCustom: false, SkillKey: '3', Name: '3', Sequence: '' },
    { PresetId: '', IsCustom: false, SkillKey: 'X', Name: 'X', Sequence: '' },
  ],
  TurnSequencePresets: [
    { Id: 'demo-preset-1', Name: '共鸣魔法', Sequence: 'Q, 1, Space' },
    { Id: 'demo-preset-2', Name: '恢复瓶', Sequence: 'Q, 2, Space' },
  ],
  NormalReleaseConfigs: [
    {
      Id: 'demo-normal-1',
      Name: '默认配置',
      Steps: [
        { PresetId: '', IsCustom: false, SkillKey: '1', Name: '1', Sequence: '' },
        { PresetId: '', IsCustom: false, SkillKey: '2', Name: '2', Sequence: '' },
        { PresetId: '', IsCustom: false, SkillKey: '3', Name: '3', Sequence: '' },
        { PresetId: '', IsCustom: false, SkillKey: '4', Name: '4', Sequence: '' },
        { PresetId: '', IsCustom: false, SkillKey: 'X', Name: 'X', Sequence: '' },
      ],
    },
  ],
  SelectedNormalReleaseConfigId: 'demo-normal-1',
  FlowerSeedReleaseConfigs: [
    {
      Id: 'demo-flower-1',
      Name: '默认配置',
      Steps: [
        { PresetId: '', IsCustom: false, SkillKey: 'S', Name: 'S', Sequence: '' },
        { PresetId: '', IsCustom: false, SkillKey: '1', Name: '1', Sequence: '' },
        { PresetId: '', IsCustom: false, SkillKey: '2', Name: '2', Sequence: '' },
        { PresetId: '', IsCustom: false, SkillKey: '3', Name: '3', Sequence: '' },
      ],
    },
    {
      Id: 'demo-flower-2',
      Name: '速刷阵容',
      Steps: [
        { PresetId: '', IsCustom: false, SkillKey: '1', Name: '1', Sequence: '' },
        { PresetId: '', IsCustom: false, SkillKey: '2', Name: '2', Sequence: '' },
      ],
    },
  ],
  SelectedFlowerSeedReleaseConfigId: 'demo-flower-1',
  LegendaryReleaseConfigs: [
    {
      Id: 'demo-legend-1',
      Name: '默认配置',
      Steps: [
        { PresetId: '', IsCustom: false, SkillKey: '1', Name: '1', Sequence: '' },
        { PresetId: '', IsCustom: false, SkillKey: '2', Name: '2', Sequence: '' },
        { PresetId: '', IsCustom: false, SkillKey: '3', Name: '3', Sequence: '' },
        { PresetId: '', IsCustom: false, SkillKey: 'X', Name: 'X', Sequence: '' },
      ],
    },
  ],
  SelectedLegendaryReleaseConfigId: 'demo-legend-1',
  EncounterRelievedAction: 3, // Capture
  PlayerNumber: 1,
  KeyboardInputMethod: 2, // Interception
  SkillSelectionActionDelayMs: 500,
  SkillSelectionRetryDelayMs: 4000,
  KeyboardHoldDurationMs: 100,
  KeyboardIntervalMs: 500,
  CaptureKeyboardIntervalMs: 500,
  BloodlineCaptureFilter: {
    IsEnabled: true,
    CaptureQiYi: true,
    CaptureHunXue: false,
    CaptureWuRan: true,
    CaptureNormal: false,
    CaptureUnrecognized: true,
  },
  SpiritCaptureFilter: {
    Mode: 2, // Whitelist
    AllowUnrecognizedName: true,
    Blacklist: [],
    Whitelist: [
      {
        Id: 'demo-chain-pudding',
        Names: ['果冻', '抹茶布丁', '椰浆布丁', '熔岩布丁'],
      },
      {
        Id: 'demo-chain-dimo',
        Names: ['迪莫'],
      },
    ],
  },
}

const dailySettings = {
  Tasks: [
    { Kind: 1, IsEnabled: true },  // Mail
    { Kind: 9, IsEnabled: true },  // FlowerSeedCheck
    { Kind: 3, IsEnabled: false }, // FlowerSeedChallenge
    { Kind: 2, IsEnabled: false }, // LegendaryChallenge
    { Kind: 0, IsEnabled: true },  // StaminaCrafting
    { Kind: 4, IsEnabled: true },  // Gardening
    { Kind: 7, IsEnabled: true },  // Sell
    { Kind: 8, IsEnabled: true },  // EveningRest
    { Kind: 5, IsEnabled: true },  // BattlePassRewards
  ],
  Challenges: {
    ReuseEquippedSeed: false,
    GardenSeed: '向阳花',
    SeedsPerPlot: 2,
    SaleFlower: '向阳花',
    SaleQuantity: 36,
    LegendaryTargetName: '圣羽翼王',
    LegendaryDifficulty: 3,
    UseLegendaryMarkWhenInsufficient: true,
    LegendaryChallengeRunCount: 3,
    FlowerSeedRunCount: 6,
    FlowerSeedTargetNumber: 0,
    FlowerSeedAtTargetLocation: false,
    FlowerSeedPreferCondensedMark: true,
    LegendaryAtTargetLocation: false,
    EveningRestStarlightThreshold: 1200,
    StaminaCraftingProduct: 0,
    FlowerSeedOptions: [],
  },
}

const pendingShinyCaptures = mode === 'pending-shiny'
  ? [
      {
        Id: 'demo-pending-1',
        Name: '迪莫',
        RawText: '迪莫',
        Season: 'S6',
        DetectedAt: '2027-01-01T10:12:00+08:00',
      },
    ]
  : []

const statisticsData = {
  Info: {
    Format: 'RocoPilot.Statistics',
    Version: '3.0',
    ExportApp: 'RocoPilot',
    ExportedAt: '2027-01-01T12:00:00+08:00',
  },
  Accounts: [
    {
      Uid: '10000001',
      Seasons: [
        {
          Id: 'S6',
          Name: 'S6赛季',
          DateRange: '2026/12/31-2027/3/10',
          EncounterTypeName: '童心',
          Encounters: [
            { Name: '迪莫', Count: 28, Season: 'S6', LastCapturedAt: '2027-01-01T10:00:00+08:00' },
            { Name: '喵喵', Count: 14, Season: 'S6', LastCapturedAt: '2027-01-01T10:05:00+08:00' },
            { Name: '火花', Count: 9, Season: 'S6', LastCapturedAt: '2027-01-01T10:10:00+08:00' },
            { Name: '水蓝蓝', Count: 5, Season: 'S6', LastCapturedAt: '2027-01-01T10:15:00+08:00' },
          ],
          ShinyCaptures: [
            { Id: 'demo-shiny-1', Name: '迪莫', Season: 'S6', CapturedAt: '2026-12-31T18:30:00+08:00', EncounterCountBeforeCapture: 42 },
            { Id: 'demo-shiny-2', Name: '喵喵', Season: 'S6', CapturedAt: '2027-01-01T20:15:00+08:00', EncounterCountBeforeCapture: 19 },
          ],
          EncounterCountResets: [],
        },
      ],
      PendingShinyCaptures: pendingShinyCaptures,
      PendingEncounters: [],
    },
  ],
  DeletedAccounts: {},
}

const demoAnnouncementFeed = {
  SchemaVersion: 1,
  UpdatedAtUtc: '2027-01-01T12:00:00Z',
  Announcements: [
    {
      Id: 'demo-s6-ready',
      Title: 'S6 赛季适配说明',
      Content: '已完成 **S6 赛季** 奇遇计数与自动战斗适配：\n\n- 新精灵收录可在「实时」页点击 **同步图鉴数据** 更新。\n- 运行自动挑战与一键兑换时请保持游戏窗口位于前台且为 `16:9` 分辨率。',
      Level: 'important',
      IsPinned: true,
      IsArchived: false,
      PublishedAtUtc: '2027-01-01T04:00:00Z',
      LinkText: '查看使用文档',
      LinkUrl: 'https://felixhenrikchristian.github.io/RocoPilot/document/',
    },
    {
      Id: 'demo-redeem-sync',
      Title: '兑换码与日常清单提示',
      Content: '封面右上角礼包入口支持每日同步最新可用兑换码，可在启动会话后一键自动领取。',
      Level: 'normal',
      IsPinned: false,
      IsArchived: false,
      PublishedAtUtc: '2026-12-28T10:00:00Z',
    },
  ],
}

const announcementState = {
  ReadAnnouncementIds: ['demo-s6-ready', 'demo-redeem-sync'],
  AutoShownAnnouncementIds: ['demo-s6-ready'],
  NotifiedAnnouncementIds: ['demo-s6-ready', 'demo-redeem-sync'],
  LastSyncedAtUtc: '2027-01-01T12:05:00Z',
  CachedFeed: demoAnnouncementFeed,
}

const localSettings = {
  AppBackgroundRequestedTheme: JSON.stringify('Dark'),
  AppAccentPalette: JSON.stringify('Amber'),
  EncounterStatisticsEnabled: JSON.stringify(true),
  InfoOverlayEncounterPanelEnabled: JSON.stringify(true),
  InfoOverlayMaterial: JSON.stringify('ClassicObsidian'),
  InfoOverlayOpacityPercent: JSON.stringify(88),
  InfoOverlayLiquidGlassTintPercent: JSON.stringify(12),
  InfoOverlayLiquidGlassBlurPx: JSON.stringify(1.0),
  NotificationEnabled: JSON.stringify(true),
  NotificationSoundEnabled: JSON.stringify(true),
  AutoBattleSettings: JSON.stringify(autoBattle),
  DailyTaskSettings: JSON.stringify(dailySettings),
  StatisticsData: JSON.stringify(statisticsData),
  AnnouncementState: JSON.stringify(announcementState),
}

const outPath = path.join(outDir, 'LocalSettings.json')
fs.writeFileSync(outPath, JSON.stringify(localSettings, null, 2), 'utf-8')
fs.writeFileSync(path.join(outDir, 'demo-announcements.json'), JSON.stringify(demoAnnouncementFeed, null, 2), 'utf-8')
console.log(`[demo-settings] Wrote isolated demo data (${mode}) -> ${outPath}`)
