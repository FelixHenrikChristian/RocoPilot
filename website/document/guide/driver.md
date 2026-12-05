---
title: 驱动配置
icon: microchip
description: 安装或卸载 Interception 输入驱动，用于自动战斗、挑战任务与每日清单。
---

# 驱动配置

RocoPilot 的所有自动模拟输入功能（自动战斗、花种挑战、传说精灵、每日清单）均依赖 **Interception** 驱动；旧版的 `PostMessage` 和 `SendInput` 均已在游戏中失效。

::: info 什么时候不需要安装？
如果只使用 **奇遇计数**、**精灵图鉴** 或 **截图热键**，无需安装任何驱动，可直接跳过本页。
:::

## 自动安装（推荐）

1. 打开 RocoPilot，进入左侧 **启动** 页并展开 **启动任务** 卡片。
2. 将 **按键输入方式** 切换为 `Interception`。
3. 应用检测到未安装驱动时会弹出安装引导——点击 **下载并安装**，按系统提示允许管理员权限。
4. 安装完成后**重启电脑**（未重启前驱动不会生效）。
5. 重启后打开游戏和 RocoPilot，确认输入方式为 `Interception` 即可使用。

## 手动安装与卸载（可选）

如果自动安装失败，或日后需要卸载驱动，可通过命令行操作：

1. 前往 [Interception Releases](https://github.com/oblitum/Interception/releases/latest) 下载 `Interception.zip` 并解压。
2. 进入解压后的 `command line installer` 目录，以**管理员身份**打开终端。
3. 按需执行以下命令，完成后**重启电脑**：

::: tabs

@tab 安装驱动

```powershell
.\install-interception.exe /install
```

@tab 卸载驱动

```powershell
.\install-interception.exe /uninstall
```

:::

## 注意事项

- 若重启后日志提示「Interception 未找到可用键盘设备」，在键盘上任按一个键后重试或重启 RocoPilot 即可。
- 运行自动操作时，需保持游戏窗口处于**前台**且不被其他窗口遮挡。
