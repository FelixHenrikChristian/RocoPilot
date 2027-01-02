# 本地截图测试

完整游戏截图、截图回放素材及其来源索引仅保存在本地，不提交到公共仓库。

- `LocalScreenshots/`：原图归档，按日期和功能保存，保留原图，不覆盖历史素材。
- `Fixtures/`：本地测试图片，按测试代码引用的文件名放置；公开网页的 HTML 测试素材仍纳入版本管理。
- `SCREENSHOT_CATALOG.md`、`LOCAL_FIXTURES.md`：本地来源、界面状态、派生素材与验证记录，均由 Git 忽略。

应用必需的小型识别模板位于应用的 `Configuration/RecognitionAssets/`，提交前检查不含 UID、玩家昵称、聊天或其他个人信息。官网展示截图只使用演示数据。

在仓库根目录运行：

```powershell
dotnet test RocoPilot.Tests -p:Platform=x64
```

缺少本地截图时，对应回放测试报告为跳过，不计为通过；其余测试正常执行。补充素材后重新构建，避免使用 `--no-build` 读取旧输出。迁移机器时自行传输本地素材和索引，不通过公开 Git 仓库同步。

`AutoSkipTests` 使用输入记录器验证自动跳过。缓存帧、奖励弹窗切换、按键提示及透明模板测试直接使用应用内小模板，不依赖私有截图。掩码测试覆盖深浅背景和纯色反例，检查 100%、75% 和 50% 三档缩放。`RuntimeTaskStartupTests` 另行验证异色保护与开关持久化。

`GiftBallTests` 回放 `LocalScreenshots/2027-01-02/gift-ball/` 中的 `ready`、`plaza`、`house`（三个背景的动作菜单）、`bag`（选中第 2 格且数量为 1）、`confirm`（确认 50 个）及 `active`（橙色赠送图标）六张 PNG。输入记录器验证数量核对、确认、等待橙色动作结束及循环计数。

实机截图回放包括炼金对话与选项切换，以及以下 `Fixtures/auto-skip-*.png` 素材。缺图时只跳过对应回放。

- `skip`、`confirm` 分别为带跳过按钮的对话和跳过剧情确认弹窗，均为 1920×1080。
- `bright` 为 1920×1080 的亮色草地背景对话，左上角有跳过按钮，右上角有 Tab。
- `blue` 为 1920×1080 的蓝色背景对话，左上角的跳过图标和 Esc 键帽横跨两种背景色。
- `attic` 为 1920×1080 的魔法石对话，用于验证跳过弹窗未出现时的重试和对话推进。
- `reward` 为 1344×756 的「获得奖励」弹窗，`quest` 为 1728×972 的「任务·旅途」页面。
- `review`、`review-full` 为金牌信使噜噜「回顾 / 下次吧」的 1536×864 和 1920×1080 原图，验证由玩家手动选择。
- `time` 和 `alchemy` 分别为 1152×648 的「魔力之源」和炼金菜单，验证手动选择时无自动输入。
- `black`、`dialogue`、`choice` 分别为黑底白字、带 Tab 的普通对话和带选项的对话，均为 1536×864。
- `black-next` 为 1536×864 的第二段黑底白字旁白，与 `black` 连续回放，中间无亮屏帧。
- `crystal` 为 1728×972 的晶石黑屏旁白，验证同一段文字停留时的延时重试。
- `world` 为 1920×1080 的大世界画面，用于验证对话结束后停止点击。
- `chapel` 为 1920×1080 的教堂旁白，右上角同时有 Tab，底部有三点提示。
- `short-dialogue` 为 1152×648 的普通对话，`narration` 为 1344×756 的三点旁白。
- `star-dialogue` 为 1152×648 的星标对话，角落无 Tab，用于复现「圣剑！住手！」卡住的画面。

`ChallengeRecognitionResolutionTests` 覆盖凝练印记的选中状态、数量不足提示，以及跳过回合的顺延箭头与队列变化。运行：

```powershell
dotnet test RocoPilot.Tests -p:Platform=x64 --filter FullyQualifiedName~ChallengeRecognitionResolutionTests
```

- 七档 16:9 客户区（960×540 至 2560×1440）分别覆盖无边框及 `(12,30)` 客户区偏移，复用本地捕捉和战斗截图。
- 1920×1440、3440×1440 的矩阵用例是按顶部中央／右侧锚定的合成布局，只验证坐标映射，不能代替原生布局实拍。
- 箭头位置对照通过移动实拍箭头构造；不足提示的合成对照只验证模板缩放与搜索范围。独立的实拍测试读取 `flower-seed-condensed-insufficient.png`、`flower-seed-skip-turn-second.png`（2048×1152 纯客户区），缺少时跳过。
- 原生 4:3 箭头测试使用 `1920x1440.json` 和对应模板，读取 `flower-seed-skip-turn-first-4x3.png`、`flower-seed-skip-turn-second-4x3.png`（1920×1440 纯客户区），缺少时跳过。来源和裁剪记录只写入本地索引。

`BattlePassTextLocatorTests` 验证全客户区 OCR 定位“通行证”：覆盖跨赛季本地参考图、多档缩放、客户区偏移、文字移位、文字缺失、同名文字歧义及非入口页面。只在找到唯一精确文字时返回点击区域；缺少素材明确跳过。视频参考图不能替代游戏窗口实拍，也不证明其他赛季的日常任务页布局一致。

```powershell
dotnet test RocoPilot.Tests -c Release -p:Platform=x64 --filter FullyQualifiedName~BattlePass
```
