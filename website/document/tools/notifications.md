---
title: 系统通知
description: 开启 Windows 原生提醒、提示音与测试通知，了解各类通知的配图与点击行为。
---

在 **通知** 页配置 Windows 原生提醒，用于在切屏或挂机时第一时间掌握异色出现、每日汇总和任务异常。

- **设置位置**：左侧导航 **通知**

![通知页：Windows 通知开关、提示音与测试按钮](/screenshots/app/notifications-overview.png)

## 配置项说明

| 配置项 | 默认值 | 作用 |
| --- | --- | --- |
| **Windows 通知** | 开启 | 控制是否发送异色提醒、软件新公告提醒、新兑换码提醒、任务出错、独立挑战完成与每日清单汇总通知 |
| **通知提示音** | 开启 | 独立控制通知是否使用系统默认提示音 |
| **测试通知 → 发送** | — | 立即发送一条测试通知，检查弹窗和提示音是否正常 |

## 通知配图与点击行为

| 通知类型 | 附带游戏画面 | 点击通知后 | 截图保存目录 |
| --- | --- | --- | --- |
| **实时异色提醒** | 当时游戏原图 | 切回游戏窗口 | `%LOCALAPPDATA%\RocoPilot\Screenshots\Shiny` |
| [检查花种](../daily/flower-seed-check.md) 发现异色 | 花种列表缩略图 | 切回游戏窗口 | `%LOCALAPPDATA%\RocoPilot\Screenshots\Notifications`（保留最近 20 张） |
| **任务出错 / 每日清单未完成** | 出错画面缩略图 | 切回游戏窗口 | `%LOCALAPPDATA%\RocoPilot\Screenshots\Notifications`（保留最近 20 张） |
| **单独挑战完成** | 完成画面缩略图 | 打开 RocoPilot | 同上（保留最近 20 张） |
| **每日清单完成** | 无配图 | 打开 RocoPilot | — |
| [发现新公告](../launch/announcements.md) | 无配图 | 打开 RocoPilot | — |
| [发现新兑换码](../launch/redeem-codes.md) | 无配图 | 打开 RocoPilot | — |

::: warning 收不到 Windows 通知怎么办？
- 请确认你是**以普通用户身份**启动 RocoPilot（Windows 不支持以管理员身份运行的应用发送原生通知）。
- 检查 Windows 系统通知权限、专注助手 / 勿扰模式，并用 **测试通知** 验证。
- 关闭通知时不再保存异色提醒截图，但异色保护暂停与待确认列表仍正常工作。
:::
