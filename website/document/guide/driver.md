---
title: 驱动配置
description: 安装或卸载 Interception 输入驱动，用于自动战斗、自动跳过、挑战任务与每日清单。
---

RocoPilot 的自动战斗、自动跳过、花种挑战、传说精灵和每日清单均依赖 **Interception** [+Interception] 驱动。旧版的 `PostMessage` 和 `SendInput` 均已在游戏中失效。

::: info 什么时候不需要安装？
如果只使用 **奇遇计数**、**精灵图鉴** 或 **截图热键**，无需安装任何驱动，可直接跳过本页。
:::

::: warning 安装前须知
Interception 属于 Windows 内核级键鼠过滤驱动。安装前建议先**创建系统还原点**，并注意避免杀毒软件或反作弊程序拦截驱动文件。

若驱动注册表已写入但驱动文件被拦截或安装异常，重启后可能出现**登录界面键鼠全部失效**。如遇此情况，数据不会丢失，请按文末 [重启后键鼠失效怎么办](#重启后键鼠失效怎么办) 在恢复环境中移除过滤项即可恢复。
:::

## 自动安装 <Badge type="tip" text="推荐" />

::: steps

1. 打开启动任务配置

   打开 RocoPilot，进入左侧 **启动** 页并展开 **启动任务** 卡片。

2. 触发安装引导

   当 **按键输入方式** 为 `Interception` 且尚未安装驱动时，以下任一操作都会自动弹出安装引导：
   - 在启动页手动将 **按键输入方式** 切换为 `Interception`；
   - 开启自动战斗或自动跳过后在启动页点击 **启动**；
   - 启动任意独立任务或每日清单。

3. 确认风险并执行安装

   在弹窗中阅读风险提示并勾选 **我已了解上述风险，愿意继续安装**，点击 **下载并安装**，按系统提示允许管理员权限。

4. 重启电脑

   安装完成后 ==必须重启电脑=={.warning} （未重启前驱动不会生效）。

5. 验证就绪

   重启后打开游戏和 RocoPilot，确认输入方式为 `Interception` 即可使用。

:::

## 手动安装与卸载 <Badge type="info" text="可选" />

如果自动安装失败，或日后需要卸载驱动，可通过命令行操作：

:::: steps

1. 下载并解压安装包

   前往 [Interception Releases](https://github.com/oblitum/Interception/releases/latest) 下载 `Interception.zip` 并解压。

2. 以管理员身份打开终端

   进入解压后的 `command line installer` 目录，右键以**管理员身份**打开 PowerShell / 终端。

   > 不要直接双击 `install-interception.exe`——不带参数直接运行只会闪一下关闭，不会执行安装或卸载。

3. 执行安装或卸载命令并重启电脑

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

   命令执行完成后，**重启电脑**使更改生效。

::::

## 注意事项

- 若重启后日志提示「Interception 未找到可用键盘设备」，在键盘上任按一个键后重试或重启 RocoPilot 即可。
- 运行自动操作时，需保持游戏窗口处于**前台**且不被其他窗口遮挡。

## 重启后键鼠失效怎么办

如果安装 Interception 后重启进入 Windows 登录界面时，**所有键盘和鼠标都无法响应**（常见原因是驱动文件被杀毒软件/反作弊程序隔离拦截、安装异常，或与其他键鼠过滤驱动冲突，导致键鼠驱动栈加载失败），可以通过 Windows 恢复环境（WinRE）快速恢复。恢复环境使用独立驱动，键盘和鼠标在其中均可正常操作。

:::: steps

1. 进入 Windows 恢复环境（WinRE）

   开机看到 Windows 徽标或转圈画面时，长按电源键 5~10 秒强制关机；重复 2~3 次，直到屏幕出现 **正在准备自动修复**，然后依次点击 **高级选项 → 疑难解答 → 高级选项**。

2. 优先尝试系统还原

   如果有安装驱动前的系统还原点，直接点击 **系统还原** 并按引导还原重启即可。

3. 通过离线注册表移除驱动过滤项（无还原点时使用）

   点击 **命令提示符**，按以下顺序操作：

   1. 确认系统盘符（恢复环境中 C 盘有时会顺延为 D 盘）：

      ```cmd
      dir C:\Windows
      ```

      若提示找不到路径，依次尝试 `dir D:\Windows` 等盘符（以下步骤以 `C:` 为例，若实际盘符不同请对应替换）。

   2. 挂载本地系统的注册表配置单元：

      ```cmd
      reg load HKLM\OFFLINE C:\Windows\System32\config\SYSTEM
      ```

   3. 输入 `regedit` 回车打开注册表编辑器，依次定位到以下两项（如果 `ControlSet002` 也存在，请一并检查）：

      - **键盘**：`HKEY_LOCAL_MACHINE\OFFLINE\ControlSet001\Control\Class\{4d36e96b-e325-11ce-bfc1-08002be10318}`
        双击右侧 `UpperFilters`，**只删除 `keyboard` 这一行**，保留 `kbdclass` 及其他原有条目。
      - **鼠标**：`HKEY_LOCAL_MACHINE\OFFLINE\ControlSet001\Control\Class\{4d36e96f-e325-11ce-bfc1-08002be10318}`
        双击右侧 `UpperFilters`，**只删除 `mouse` 这一行**，保留 `mouclass` 及其他原有条目。

      ::: danger 切勿删除系统原生驱动项
      只能删除 `keyboard` 和 `mouse`，**不要删除 `kbdclass` 和 `mouclass`**，否则系统原生键鼠驱动无法加载。
      :::

   4. 关闭注册表编辑器，回到命令提示符卸载配置单元：

      ```cmd
      reg unload HKLM\OFFLINE
      ```

   5. 关闭命令提示符，点击 **继续使用 Windows** 重启，键鼠即可恢复正常。

::::

::: tip 为什么不能在恢复环境里直接运行 `/uninstall`？
在 WinRE 命令提示符中运行 `install-interception.exe /uninstall` 只会修改恢复环境自身的临时注册表（`X:\`），不会改动本地系统盘的注册表，因此必须使用 `reg load` 挂载离线注册表进行清理。
:::

[+Interception]: Windows 驱动级键鼠输入框架，由系统内核层接管模拟输入；安装或卸载完成后均需重启电脑才会生效。
