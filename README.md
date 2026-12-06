<div align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset=".github/assets/readme-hero-dark.png" />
    <source media="(prefers-color-scheme: light)" srcset=".github/assets/readme-hero-light.png" />
    <img src=".github/assets/readme-hero-light.png" width="256" alt="RocoPilot" />
  </picture>

  <h1>RocoPilot</h1>

  <p><strong>让冒险更轻松</strong> — 面向《洛克王国：世界》的开源 Windows 桌面辅助工具</p>

  <p>
    <img src="https://img.shields.io/badge/platform-Windows-0078D4?logo=windows" alt="Windows" />
    <a href="https://github.com/FelixHenrikChristian/RocoPilot/releases/latest"><img src="https://img.shields.io/github/v/release/FelixHenrikChristian/RocoPilot?label=version" alt="Release version" /></a>
    <a href="https://github.com/FelixHenrikChristian/RocoPilot/releases"><img src="https://img.shields.io/github/downloads/FelixHenrikChristian/RocoPilot/total?label=downloads" alt="Downloads" /></a>
    <a href="LICENSE"><img src="https://img.shields.io/github/license/FelixHenrikChristian/RocoPilot" alt="License" /></a>
  </p>

  <p>
    <a href="https://felixhenrikchristian.github.io/RocoPilot/">🌐 <strong>官网首页</strong></a>
    &nbsp;·&nbsp;
    <a href="https://felixhenrikchristian.github.io/RocoPilot/download/">⬇️ <strong>下载安装</strong></a>
    &nbsp;·&nbsp;
    <a href="https://felixhenrikchristian.github.io/RocoPilot/document/">📖 <strong>使用文档</strong></a>
    &nbsp;·&nbsp;
    <a href="https://felixhenrikchristian.github.io/RocoPilot/document/reference/faq.html">❓ <strong>常见问题</strong></a>
    &nbsp;·&nbsp;
    <a href="https://github.com/FelixHenrikChristian/RocoPilot/issues">💬 <strong>问题反馈</strong></a>
  </p>
</div>

## 🖼️ 界面预览

<p align="center">
  <img src="website/.vuepress/public/screenshots/app/launch-overview.png" width="780" alt="RocoPilot 主界面" />
</p>

<details>
<summary>📂 查看更多界面截图（多账号统计 · 每日清单 · 战斗配置）</summary>
<br />
<p align="center">
  <img src="website/.vuepress/public/screenshots/app/statistics-overview.png" width="780" alt="多账号统计与异色确认" />
</p>
<p align="center">
  <img src="website/.vuepress/public/screenshots/app/daily-overview.png" width="780" alt="每日清单与任务配置" />
</p>
<p align="center">
  <img src="website/.vuepress/public/screenshots/app/battle-release-order.png" width="780" alt="多套战斗配置与释放顺序" />
</p>
</details>

## ✨ 核心功能

<table>
  <tr>
    <td width="50%" valign="top">
      <a href="https://felixhenrikchristian.github.io/RocoPilot/document/launch/overlay.html"><strong>✨ 奇遇计数与遮罩</strong></a><br />
      顶部灵动岛与奇遇面板实时刷新，按账号赛季自动累计，识别异色立即暂停待核对。
    </td>
    <td width="50%" valign="top">
      <a href="https://felixhenrikchristian.github.io/RocoPilot/document/realtime/auto-battle/"><strong>⚔️ 自动战斗与筛选</strong></a><br />
      分场景维护多套技能顺序与公共序列，支持跳过回合、血脉筛选与进化链黑白名单。
    </td>
  </tr>
  <tr>
    <td width="50%" valign="top">
      <a href="https://felixhenrikchristian.github.io/RocoPilot/document/tasks/flower-seed.html"><strong>🌱 花种与传说挑战</strong></a><br />
      自动扫描刷新目标、导航传送并连续战斗捕捉，支持自定义难度、次数与印记策略。
    </td>
    <td width="50%" valign="top">
      <a href="https://felixhenrikchristian.github.io/RocoPilot/document/daily/"><strong>📋 每日清单</strong></a><br />
      自由勾选并拖动排序，一键串行完成邮件、挑战、种菜、出售与通行证等日常任务。
    </td>
  </tr>
  <tr>
    <td width="50%" valign="top">
      <a href="https://felixhenrikchristian.github.io/RocoPilot/document/statistics/records.html"><strong>☁️ 统计与云同步</strong></a><br />
      按 UID 与赛季独立记账，支持新赛季暂存归档、导入导出及 Cloudflare R2 云同步。
    </td>
    <td width="50%" valign="top">
      <a href="https://felixhenrikchristian.github.io/RocoPilot/document/tools/hotkeys.html"><strong>🛠️ 图鉴、热键与通知</strong></a><br />
      内置精灵图鉴同步、前台一键截图热键、Windows 原生通知、实时日志与应用更新。
    </td>
  </tr>
</table>

## 🚀 快速开始

1. **下载安装包**
   - **官方发布源**：前往 [GitHub Releases](https://github.com/FelixHenrikChristian/RocoPilot/releases/latest) 下载 `RocoPilot-Setup.exe`，同步查阅完整更新日志与历史版本。
   - **国内直连分流**：前往 [官网下载页](https://felixhenrikchristian.github.io/RocoPilot/download/) 使用 Cloudflare R2 免代理高速分流（与官方构建完全一致）。
2. **安装并普通启动**
   - 运行 `RocoPilot-Setup.exe` 完成安装后，请直接以 **普通用户身份** 启动（不要勾选「以管理员身份运行」，以免影响 Windows 系统通知与拖动排序）。
3. **按需配置输入驱动**
   - **仅使用奇遇计数、精灵图鉴或截图热键**：无需安装驱动，在「启动」页点击 **启动** 即可开始。
   - **使用自动战斗、挑战任务或每日清单**：在「启动」页将按键输入方式切换为 `Interception`，按应用弹窗引导完成自动安装并 **重启电脑**（详见 [驱动配置](https://felixhenrikchristian.github.io/RocoPilot/document/guide/driver.html)）。
4. **查阅完整指南**
   - 各页面详细配置、多设备同步教程与故障排查请访问 [RocoPilot 使用文档](https://felixhenrikchristian.github.io/RocoPilot/document/) 与 [常见问题](https://felixhenrikchristian.github.io/RocoPilot/document/reference/faq.html)。

<details>
<summary>🔧 从源码构建（开发者）</summary>

环境要求：Windows 10 / 11（64 位）、.NET 10 SDK（构建应用）、Node.js 20+（预览官网文档）。

```powershell
# 构建 Release x64 桌面应用
dotnet build RocoPilot/RocoPilot.csproj -c Release -p:Platform=x64

# 本地预览官网文档
npm install
npm run docs:dev
```

</details>

## 💡 使用须知

> [!IMPORTANT]
>
> - **窗口与分辨率**：游戏客户区比例需为 `16:9` 或 `4:3`（日常与挑战优先推荐 `16:9`）；运行期间请保持游戏窗口可见，自动按键时保持游戏窗口处于前台。
> - **重要结果人工核对**：图像识别可能受特效或遮挡影响出现误差；实时识别到异色会自动暂停本场操作，请在统计页核对后再确认入账。
> - **数据备份**：执行导入、清空统计或恢复默认设置前，建议先在「统计 → 设置 → 导出数据」保留备份。
> - **开源免责声明**：本项目仅供个人学习与交流使用，请遵守游戏规则与平台条款，使用风险自负。

## 📜 开源协议

本项目基于 [GPL-3.0](LICENSE) 许可证开源发布。
