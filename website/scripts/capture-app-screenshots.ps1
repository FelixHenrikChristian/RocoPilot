<#
.SYNOPSIS
    使用隔离演示数据自动截取 RocoPilot 官网应用内截图（共 19 张）。
.DESCRIPTION
    通过 LocalSettingsOptions__ApplicationDataFolder 指向临时目录注入虚拟演示数据，
    不读取也不修改本机真实配置；通过 UI Automation 导航各页面与子窗口并用 PrintWindow 抓图。
.EXAMPLE
    npm run docs:screenshots
    npm run docs:screenshots -- -List
    npm run docs:screenshots -- -Only daily,statistics
    npm run docs:screenshots -- -Only spirit-catalog,statistics-shiny-confirm
#>
[CmdletBinding()]
param(
    [string[]]$Only = @(),
    [ValidateSet('Release', 'Debug')]
    [string]$Configuration = 'Release',
    [string]$ExePath = '',
    [string]$OutputDir = '',
    [switch]$KeepTemp,
    [switch]$List
)

$ErrorActionPreference = 'Stop'

# Support comma-separated -Only values (e.g. -Only daily,statistics)
$normalizedOnly = New-Object System.Collections.Generic.HashSet[string]([System.StringComparer]::OrdinalIgnoreCase)
foreach ($entry in $Only) {
    foreach ($part in ($entry -split ',')) {
        $trimmed = $part.Trim()
        if ($trimmed) { [void]$normalizedOnly.Add($trimmed) }
    }
}

$shotCatalog = @(
    @{ Id = 'launch-overview';          Group = 'launch';        Desc = '启动页默认总览' }
    @{ Id = 'launch-options';           Group = 'launch';        Desc = '启动页展开配置' }
    @{ Id = 'announcements-dialog';     Group = 'announcements'; Desc = '公告弹窗' }
    @{ Id = 'redeem-codes-dialog';      Group = 'redeem';        Desc = '兑换码弹窗' }
    @{ Id = 'realtime-overview';        Group = 'realtime';      Desc = '实时页默认总览' }
    @{ Id = 'realtime-options';         Group = 'realtime';      Desc = '实时页展开奇遇计数与自动战斗' }
    @{ Id = 'spirit-catalog';           Group = 'catalog';       Desc = '精灵图鉴子窗口' }
    @{ Id = 'battle-shared-sequences';  Group = 'battle';        Desc = '战斗配置：自定义动作' }
    @{ Id = 'battle-release-order';     Group = 'battle';        Desc = '战斗配置：释放顺序与多套配置' }
    @{ Id = 'battle-bloodline-filter';  Group = 'battle';        Desc = '战斗配置：捕捉筛选' }
    @{ Id = 'flower-seed-options';      Group = 'tasks';         Desc = '任务页：花种挑战展开配置' }
    @{ Id = 'legendary-options';        Group = 'tasks';         Desc = '任务页：传说精灵展开配置' }
    @{ Id = 'daily-overview';           Group = 'daily';         Desc = '每日清单页' }
    @{ Id = 'statistics-overview';      Group = 'statistics';    Desc = '统计页总览' }
    @{ Id = 'statistics-cloud-sync';    Group = 'statistics';    Desc = '统计云同步窗口顶部' }
    @{ Id = 'statistics-cloud-actions'; Group = 'statistics';    Desc = '统计云同步窗口底部操作' }
    @{ Id = 'hotkeys-overview';         Group = 'hotkeys';       Desc = '热键绑定页' }
    @{ Id = 'notifications-overview';   Group = 'notifications'; Desc = '通知页展开配置' }
    @{ Id = 'logs-overview';            Group = 'logs';          Desc = '独立日志页' }
    @{ Id = 'settings-overview';        Group = 'settings';      Desc = '设置页（含文件目录与版本）' }
    @{ Id = 'statistics-shiny-confirm'; Group = 'shiny-confirm'; Desc = '确认异色捕获弹窗（自动裁切模态框）' }
)

if ($List) {
    Write-Output "可自动截取的官网应用截图（共 $($shotCatalog.Count) 张）："
    Write-Output ""
    $shotCatalog | ForEach-Object {
        Write-Output ("  {0,-28} [group: {1,-13}]  {2}" -f $_.Id, $_.Group, $_.Desc)
    }
    Write-Output ""
    Write-Output "示例：npm run docs:screenshots -- -Only daily,statistics"
    exit 0
}

function Should-Capture([string]$id, [string]$group) {
    if ($normalizedOnly.Count -eq 0) { return $true }
    return $normalizedOnly.Contains($id) -or $normalizedOnly.Contains($group)
}

# Validate unknown filters early
if ($normalizedOnly.Count -gt 0) {
    $validKeys = New-Object System.Collections.Generic.HashSet[string]([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($s in $shotCatalog) {
        [void]$validKeys.Add($s.Id)
        [void]$validKeys.Add($s.Group)
    }
    foreach ($req in $normalizedOnly) {
        if (-not $validKeys.Contains($req)) {
            throw "未知的截图名称或分组：'$req'。请运行 -List 查看支持项。"
        }
    }
}

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
if (-not $ExePath) {
    $ExePath = Join-Path $repoRoot "RocoPilot\bin\x64\$Configuration\net10.0-windows10.0.22000.0\win-x64\RocoPilot.exe"
}
if (-not (Test-Path -LiteralPath $ExePath)) {
    throw "未找到可执行文件：$ExePath`n请先编译对应配置（例如 dotnet build RocoPilot/RocoPilot.csproj -c $Configuration -p:Platform=x64）。"
}
if (-not $OutputDir) {
    $OutputDir = Join-Path $repoRoot 'website\.vuepress\public\screenshots\app'
}
New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null

$demoScript = Join-Path $PSScriptRoot 'demo-settings.mjs'
$tempBase = [System.IO.Path]::GetFullPath([System.IO.Path]::GetTempPath()).TrimEnd('\')
$tempRoot = Join-Path $tempBase ("RocoPilot-website-screenshots-" + [Guid]::NewGuid().ToString('N'))
$mainAppData = Join-Path $tempRoot 'appdata-main'
$shinyAppData = Join-Path $tempRoot 'appdata-shiny'

Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

if (-not ('RocoScreenshotWin32' -as [type])) {
    Add-Type @"
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

public static class RocoScreenshotWin32 {
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }
    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out RECT pvAttribute, int cbAttribute);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr hWnd, IntPtr hdcBlt, uint nFlags);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

    public static List<Tuple<IntPtr, string, string>> GetAllProcessWindows(int pid) {
        var result = new List<Tuple<IntPtr, string, string>>();
        EnumWindows((hWnd, lParam) => {
            if (!IsWindowVisible(hWnd)) return true;
            uint winPid;
            GetWindowThreadProcessId(hWnd, out winPid);
            if ((int)winPid == pid) {
                var sb = new StringBuilder(256); GetWindowText(hWnd, sb, 256);
                var cb = new StringBuilder(256); GetClassName(hWnd, cb, 256);
                result.Add(Tuple.Create(hWnd, sb.ToString(), cb.ToString()));
            }
            return true;
        }, IntPtr.Zero);
        return result;
    }

    public static List<IntPtr> GetAllChildHwnds(IntPtr parent) {
        var list = new List<IntPtr>();
        EnumChildWindows(parent, (h, l) => { list.Add(h); return true; }, IntPtr.Zero);
        return list;
    }
}
"@
}

[void][RocoScreenshotWin32]::SetProcessDpiAwarenessContext([IntPtr](-4))

function Capture-WindowBitmap([IntPtr]$hwnd) {
    Start-Sleep -Milliseconds 450
    $wr = New-Object RocoScreenshotWin32+RECT
    [void][RocoScreenshotWin32]::GetWindowRect($hwnd, [ref]$wr)
    $w = $wr.Right - $wr.Left
    $h = $wr.Bottom - $wr.Top
    $fullBmp = New-Object System.Drawing.Bitmap($w, $h, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($fullBmp)
    $hdc = $g.GetHdc()
    $ok = [RocoScreenshotWin32]::PrintWindow($hwnd, $hdc, 2)
    $g.ReleaseHdc($hdc)
    $g.Dispose()
    if (-not $ok) {
        $fullBmp.Dispose()
        throw "PrintWindow failed"
    }

    $dr = New-Object RocoScreenshotWin32+RECT
    $hr = [RocoScreenshotWin32]::DwmGetWindowAttribute($hwnd, 9, [ref]$dr, 16)
    $cx = 0; $cy = 0; $cw = $w; $ch = $h
    if ($hr -eq 0 -and ($dr.Right - $dr.Left) -gt 0) {
        $cx = [Math]::Max(0, $dr.Left - $wr.Left)
        $cy = [Math]::Max(0, $dr.Top - $wr.Top)
        $cw = [Math]::Min($w - $cx, $dr.Right - $dr.Left)
        $ch = [Math]::Min($h - $cy, $dr.Bottom - $dr.Top)
    }

    $cropped = $fullBmp.Clone((New-Object System.Drawing.Rectangle($cx, $cy, $cw, $ch)), $fullBmp.PixelFormat)
    $fullBmp.Dispose()

    # Trim 1-2px pure-black DWM frame artifact that PrintWindow leaves on Win11 extended bounds
    $w2 = $cropped.Width
    $h2 = $cropped.Height
    $midX = [int]($w2 / 2)
    $midY = [int]($h2 / 2)
    $isPureBlack = {
        param($x, $y)
        $px = $cropped.GetPixel($x, $y)
        return ($px.R -eq 0 -and $px.G -eq 0 -and $px.B -eq 0)
    }
    $tl = 0; $tr = 0; $tt = 0; $tb = 0
    if ($w2 -gt 120 -and $h2 -gt 120) {
        while ($tl -lt 8 -and (& $isPureBlack $tl $midY) -and (& $isPureBlack $tl 60) -and (& $isPureBlack $tl ($h2 - 21))) { $tl++ }
        while ($tr -lt 8 -and (& $isPureBlack ($w2 - 1 - $tr) $midY) -and (& $isPureBlack ($w2 - 1 - $tr) 60) -and (& $isPureBlack ($w2 - 1 - $tr) ($h2 - 21))) { $tr++ }
        while ($tt -lt 8 -and (& $isPureBlack $midX $tt) -and (& $isPureBlack 60 $tt) -and (& $isPureBlack ($w2 - 61) $tt)) { $tt++ }
        while ($tb -lt 8 -and (& $isPureBlack $midX ($h2 - 1 - $tb)) -and (& $isPureBlack 60 ($h2 - 1 - $tb)) -and (& $isPureBlack ($w2 - 61) ($h2 - 1 - $tb))) { $tb++ }
    }
    if ($tl -gt 0 -or $tr -gt 0 -or $tt -gt 0 -or $tb -gt 0) {
        $cleanRect = New-Object System.Drawing.Rectangle($tl, $tt, ($w2 - $tl - $tr), ($h2 - $tt - $tb))
        $trimmed = $cropped.Clone($cleanRect, $cropped.PixelFormat)
        $cropped.Dispose()
        return $trimmed
    }

    return $cropped
}

function Save-WindowShot([IntPtr]$hwnd, [string]$fileName) {
    $bmp = Capture-WindowBitmap $hwnd
    try {
        $target = Join-Path $OutputDir $fileName
        $bmp.Save($target, [System.Drawing.Imaging.ImageFormat]::Png)
        Write-Output "CAPTURED: $fileName ($($bmp.Width)x$($bmp.Height))"
    } finally {
        $bmp.Dispose()
    }
}

function Save-CenteredDialogShot([IntPtr]$hwnd, [string]$fileName) {
    # WinUI 3 ContentDialog SmokeLayer can produce semi-transparent edge artifacts under PrintWindow.
    # Detect the uniform dark modal surface (#282828 = RGB 40,40,40) around the window center and crop cleanly.
    $bmp = Capture-WindowBitmap $hwnd
    try {
        $w = $bmp.Width
        $h = $bmp.Height
        $probeX = [int]($w * 0.56)
        $probeY = [int]($h * 0.34)
        $isSurface = {
            param($c)
            ([Math]::Abs($c.R - 40) -le 2) -and ([Math]::Abs($c.G - 40) -le 2) -and ([Math]::Abs($c.B - 40) -le 2)
        }

        $left = -1; $right = -1; $top = -1; $bottom = -1
        for ($x = [int]($w * 0.15); $x -lt $probeX; $x++) {
            if (& $isSurface ($bmp.GetPixel($x, $probeY))) { $left = $x; break }
        }
        for ($x = [int]($w * 0.95); $x -gt $probeX; $x--) {
            if (& $isSurface ($bmp.GetPixel($x, $probeY))) { $right = $x; break }
        }
        for ($y = [int]($h * 0.10); $y -lt $probeY; $y++) {
            if (& $isSurface ($bmp.GetPixel($probeX, $y))) { $top = $y; break }
        }
        for ($y = [int]($h * 0.95); $y -gt $probeY; $y--) {
            if (& $isSurface ($bmp.GetPixel($probeX, $y))) { $bottom = $y; break }
        }

        $target = Join-Path $OutputDir $fileName
        if ($left -gt 0 -and $right -gt $left + 200 -and $top -gt 0 -and $bottom -gt $top + 200) {
            $rect = New-Object System.Drawing.Rectangle($left, $top, ($right - $left + 1), ($bottom - $top + 1))
            $dialogBmp = $bmp.Clone($rect, $bmp.PixelFormat)
            try {
                $dialogBmp.Save($target, [System.Drawing.Imaging.ImageFormat]::Png)
                Write-Output "CAPTURED (dialog crop): $fileName ($($dialogBmp.Width)x$($dialogBmp.Height))"
            } finally {
                $dialogBmp.Dispose()
            }
        } else {
            $bmp.Save($target, [System.Drawing.Imaging.ImageFormat]::Png)
            Write-Warning "未能自动识别居中弹窗边界，已保存完整窗口：$fileName ($($bmp.Width)x$($bmp.Height))"
        }
    } finally {
        $bmp.Dispose()
    }
}

function Get-XamlRoot([IntPtr]$hwnd) {
    foreach ($ch in [RocoScreenshotWin32]::GetAllChildHwnds($hwnd)) {
        $sb = New-Object System.Text.StringBuilder 256
        [void][RocoScreenshotWin32]::GetClassName($ch, $sb, 256)
        if ($sb.ToString() -eq 'Microsoft.UI.Content.DesktopChildSiteBridge') {
            return [System.Windows.Automation.AutomationElement]::FromHandle($ch)
        }
    }
    return [System.Windows.Automation.AutomationElement]::FromHandle($hwnd)
}

function Find-ByName([System.Windows.Automation.AutomationElement]$root, [string]$name, [System.Windows.Automation.ControlType]$ctrlType = $null) {
    if ($null -eq $ctrlType) {
        $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $name)
    } else {
        $c1 = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $name)
        $c2 = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, $ctrlType)
        $cond = New-Object System.Windows.Automation.AndCondition($c1, $c2)
    }
    return $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
}

function Find-InAllProcessUI([int]$targetPid, [string]$name) {
    foreach ($w in [RocoScreenshotWin32]::GetAllProcessWindows($targetPid)) {
        foreach ($h in @($w.Item1) + [RocoScreenshotWin32]::GetAllChildHwnds($w.Item1)) {
            try {
                $el = [System.Windows.Automation.AutomationElement]::FromHandle($h)
                $found = Find-ByName $el $name
                if ($null -ne $found) { return $found }
            } catch {}
        }
    }
    return $null
}

function Activate-Element([System.Windows.Automation.AutomationElement]$el, [string]$label) {
    if ($null -eq $el) { throw "Element not found: $label" }
    $pat = $null
    if ($el.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$pat)) { $pat.Select(); return }
    if ($el.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$pat)) { $pat.Invoke(); return }
    if ($el.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$pat)) { $pat.Toggle(); return }
    if ($el.TryGetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern, [ref]$pat)) { $pat.Expand(); return }
    throw "No supported UIA pattern on $label"
}

function Invoke-ButtonByText([System.Windows.Automation.AutomationElement]$root, [string]$text) {
    $btn = Find-ByName $root $text ([System.Windows.Automation.ControlType]::Button)
    if ($null -ne $btn) { Activate-Element $btn "Btn:$text"; return }
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $text)
    $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
    foreach ($m in $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)) {
        $cur = $m
        for ($i = 0; $i -lt 5 -and $null -ne $cur; $i++) {
            if ($cur.Current.ControlType -eq [System.Windows.Automation.ControlType]::Button) {
                Activate-Element $cur "BtnParent:$text"
                return
            }
            $cur = $walker.GetParent($cur)
        }
    }
    throw "Button not found: $text"
}

function Set-Expander([System.Windows.Automation.AutomationElement]$root, [string]$title, [bool]$expand) {
    $textEl = Find-ByName $root $title ([System.Windows.Automation.ControlType]::Text)
    if ($null -eq $textEl) { $textEl = Find-ByName $root $title }
    if ($null -eq $textEl) { throw "Expander not found: $title" }
    $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
    $cur = $textEl
    for ($i = 0; $i -lt 6 -and $null -ne $cur; $i++) {
        $pat = $null
        if ($cur.TryGetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern, [ref]$pat)) {
            if ($expand) { $pat.Expand() } else { $pat.Collapse() }
            return
        }
        if ($cur.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$pat)) {
            $isOn = ($pat.Current.ToggleState -eq [System.Windows.Automation.ToggleState]::On)
            if ($isOn -ne $expand) { $pat.Toggle() }
            return
        }
        $cur = $walker.GetParent($cur)
    }
    throw "No expandable ancestor for: $title"
}

function Scroll-MainPane([System.Windows.Automation.AutomationElement]$root, [double]$verticalPercent) {
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::IsScrollPatternAvailableProperty, $true)
    $best = $null; $bestArea = 0
    foreach ($s in $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)) {
        $pat = $s.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
        if (-not $pat.Current.VerticallyScrollable) { continue }
        $r = $s.Current.BoundingRectangle
        $area = $r.Width * $r.Height
        if ($area -gt $bestArea) { $bestArea = $area; $best = $pat }
    }
    if ($null -ne $best) {
        $best.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, $verticalPercent)
    }
}

function Select-Nav([System.Windows.Automation.AutomationElement]$root, [string]$name) {
    $el = Find-ByName $root $name ([System.Windows.Automation.ControlType]::ListItem)
    if ($null -eq $el) { $el = Find-ByName $root $name }
    Activate-Element $el "Nav:$name"
    Start-Sleep -Milliseconds 550
}

function Wait-WindowByTitle([int]$targetPid, [string]$titleMatch, [int]$timeoutMs = 15000) {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt $timeoutMs) {
        foreach ($w in [RocoScreenshotWin32]::GetAllProcessWindows($targetPid)) {
            if ($w.Item2 -like "*$titleMatch*") { return $w.Item1 }
        }
        Start-Sleep -Milliseconds 200
    }
    throw "Timeout waiting for window: $titleMatch"
}

function Start-DemoApp([string]$appDataDir) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $ExePath
    $psi.WorkingDirectory = (Split-Path $ExePath -Parent)
    $psi.UseShellExecute = $false
    $psi.EnvironmentVariables['LocalSettingsOptions__ApplicationDataFolder'] = $appDataDir
    $demoAnnouncementsPath = Join-Path $appDataDir 'demo-announcements.json'
    if (Test-Path -LiteralPath $demoAnnouncementsPath) {
        $psi.EnvironmentVariables['AnnouncementSourceOptions__MetadataUrl'] = ([System.Uri]$demoAnnouncementsPath).AbsoluteUri
    }
    return [System.Diagnostics.Process]::Start($psi)
}

function Stop-DemoApp($proc) {
    if ($null -ne $proc -and -not $proc.HasExited) {
        [void]$proc.CloseMainWindow()
        Start-Sleep -Milliseconds 800
        if (-not $proc.HasExited) {
            Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
        }
    }
}

$needMainPass = (
    (Should-Capture 'launch-overview' 'launch') -or
    (Should-Capture 'launch-options' 'launch') -or
    (Should-Capture 'announcements-dialog' 'announcements') -or
    (Should-Capture 'redeem-codes-dialog' 'redeem') -or
    (Should-Capture 'realtime-overview' 'realtime') -or
    (Should-Capture 'realtime-options' 'realtime') -or
    (Should-Capture 'spirit-catalog' 'catalog') -or
    (Should-Capture 'battle-shared-sequences' 'battle') -or
    (Should-Capture 'battle-release-order' 'battle') -or
    (Should-Capture 'battle-bloodline-filter' 'battle') -or
    (Should-Capture 'flower-seed-options' 'tasks') -or
    (Should-Capture 'legendary-options' 'tasks') -or
    (Should-Capture 'daily-overview' 'daily') -or
    (Should-Capture 'statistics-overview' 'statistics') -or
    (Should-Capture 'statistics-cloud-sync' 'statistics') -or
    (Should-Capture 'statistics-cloud-actions' 'statistics') -or
    (Should-Capture 'hotkeys-overview' 'hotkeys') -or
    (Should-Capture 'notifications-overview' 'notifications') -or
    (Should-Capture 'logs-overview' 'logs') -or
    (Should-Capture 'settings-overview' 'settings')
)

$needShinyPass = Should-Capture 'statistics-shiny-confirm' 'shiny-confirm'

try {
    if ($needMainPass) {
        & node $demoScript --out $mainAppData --mode main
        if ($LASTEXITCODE -ne 0) { throw "demo-settings.mjs (main) failed" }

        $proc = Start-DemoApp $mainAppData
        try {
            $mainHwnd = Wait-WindowByTitle $proc.Id 'RocoPilot' 20000
            # 单独截每日页时也要等启动期更新检查（3s）及新兑换码（8s）提示条消失。
            Start-Sleep -Milliseconds 10000
            $mainRoot = Get-XamlRoot $mainHwnd

            # Launch page
            if (Should-Capture 'launch-overview' 'launch') {
                Save-WindowShot $mainHwnd 'launch-overview.png'
            }
            if (Should-Capture 'announcements-dialog' 'announcements') {
                Invoke-ButtonByText $mainRoot '公告'
                Start-Sleep -Milliseconds 900
                Save-WindowShot $mainHwnd 'announcements-dialog.png'
                try { Invoke-ButtonByText $mainRoot '关闭' } catch {}
                Start-Sleep -Milliseconds 500
            }
            if (Should-Capture 'redeem-codes-dialog' 'redeem') {
                Invoke-ButtonByText $mainRoot '兑换码'
                Start-Sleep -Milliseconds 1000
                Save-WindowShot $mainHwnd 'redeem-codes-dialog.png'
                try { Invoke-ButtonByText $mainRoot '关闭' } catch {}
                Start-Sleep -Milliseconds 500
            }
            if (Should-Capture 'launch-options' 'launch') {
                Set-Expander $mainRoot '启动任务' $true
                Start-Sleep -Milliseconds 350
                Set-Expander $mainRoot '信息遮罩窗口' $true
                Start-Sleep -Milliseconds 400
                Scroll-MainPane $mainRoot 100
                Start-Sleep -Milliseconds 400
                Save-WindowShot $mainHwnd 'launch-options.png'
            }

            # Realtime, Spirit Catalog & Battle Config
            $needRealtimePage = (
                (Should-Capture 'realtime-overview' 'realtime') -or
                (Should-Capture 'realtime-options' 'realtime') -or
                (Should-Capture 'spirit-catalog' 'catalog') -or
                (Should-Capture 'battle-shared-sequences' 'battle') -or
                (Should-Capture 'battle-release-order' 'battle') -or
                (Should-Capture 'battle-bloodline-filter' 'battle')
            )
            if ($needRealtimePage) {
                Select-Nav $mainRoot '实时'
                if (Should-Capture 'realtime-overview' 'realtime') {
                    Save-WindowShot $mainHwnd 'realtime-overview.png'
                }

                $needEncounterExpanded = (Should-Capture 'realtime-options' 'realtime') -or (Should-Capture 'spirit-catalog' 'catalog')
                $needBattleExpanded = (
                    (Should-Capture 'realtime-options' 'realtime') -or
                    (Should-Capture 'battle-shared-sequences' 'battle') -or
                    (Should-Capture 'battle-release-order' 'battle') -or
                    (Should-Capture 'battle-bloodline-filter' 'battle')
                )
                if ($needEncounterExpanded) {
                    Set-Expander $mainRoot '奇遇计数' $true
                    Start-Sleep -Milliseconds 350
                }
                if ($needBattleExpanded) {
                    Set-Expander $mainRoot '自动战斗' $true
                    Start-Sleep -Milliseconds 450
                }
                if (Should-Capture 'realtime-options' 'realtime') {
                    Save-WindowShot $mainHwnd 'realtime-options.png'
                }
                if (Should-Capture 'spirit-catalog' 'catalog') {
                    Invoke-ButtonByText $mainRoot '查看'
                    $catHwnd = Wait-WindowByTitle $proc.Id '精灵图鉴' 12000
                    Start-Sleep -Milliseconds 1200
                    Save-WindowShot $catHwnd 'spirit-catalog.png'
                    [void][RocoScreenshotWin32]::PostMessage($catHwnd, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero)
                    Start-Sleep -Milliseconds 500
                }
                if (
                    (Should-Capture 'battle-shared-sequences' 'battle') -or
                    (Should-Capture 'battle-release-order' 'battle') -or
                    (Should-Capture 'battle-bloodline-filter' 'battle')
                ) {
                    Invoke-ButtonByText $mainRoot '配置'
                    $battleHwnd = Wait-WindowByTitle $proc.Id '战斗配置' 12000
                    Start-Sleep -Milliseconds 800
                    $battleRoot = Get-XamlRoot $battleHwnd

                    if (Should-Capture 'battle-shared-sequences' 'battle') {
                        Save-WindowShot $battleHwnd 'battle-shared-sequences.png'
                    }
                    if (Should-Capture 'battle-release-order' 'battle') {
                        Select-Nav $battleRoot '花种战斗'
                        Start-Sleep -Milliseconds 450
                        Save-WindowShot $battleHwnd 'battle-release-order.png'
                    }
                    if (Should-Capture 'battle-bloodline-filter' 'battle') {
                        Select-Nav $battleRoot '捕捉筛选'
                        Start-Sleep -Milliseconds 1100
                        Save-WindowShot $battleHwnd 'battle-bloodline-filter.png'
                    }
                    [void][RocoScreenshotWin32]::PostMessage($battleHwnd, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero)
                    Start-Sleep -Milliseconds 500
                }
            }

            # Tasks page
            if ((Should-Capture 'flower-seed-options' 'tasks') -or (Should-Capture 'legendary-options' 'tasks')) {
                Select-Nav $mainRoot '任务'
                if (Should-Capture 'flower-seed-options' 'tasks') {
                    Set-Expander $mainRoot '花种挑战' $true
                    Start-Sleep -Milliseconds 450
                    Save-WindowShot $mainHwnd 'flower-seed-options.png'
                    if (Should-Capture 'legendary-options' 'tasks') {
                        Set-Expander $mainRoot '花种挑战' $false
                        Start-Sleep -Milliseconds 350
                    }
                }
                if (Should-Capture 'legendary-options' 'tasks') {
                    Set-Expander $mainRoot '传说精灵' $true
                    Start-Sleep -Milliseconds 450
                    Scroll-MainPane $mainRoot 100
                    Start-Sleep -Milliseconds 350
                    Save-WindowShot $mainHwnd 'legendary-options.png'
                }
            }

            # Daily page
            if (Should-Capture 'daily-overview' 'daily') {
                Select-Nav $mainRoot '每日'
                Start-Sleep -Milliseconds 550
                Save-WindowShot $mainHwnd 'daily-overview.png'
            }

            # Statistics & Cloud Sync
            if (
                (Should-Capture 'statistics-overview' 'statistics') -or
                (Should-Capture 'statistics-cloud-sync' 'statistics') -or
                (Should-Capture 'statistics-cloud-actions' 'statistics')
            ) {
                Select-Nav $mainRoot '统计'
                Start-Sleep -Milliseconds 1100
                if (Should-Capture 'statistics-overview' 'statistics') {
                    Save-WindowShot $mainHwnd 'statistics-overview.png'
                }
                if ((Should-Capture 'statistics-cloud-sync' 'statistics') -or (Should-Capture 'statistics-cloud-actions' 'statistics')) {
                    Invoke-ButtonByText $mainRoot '设置'
                    Start-Sleep -Milliseconds 600
                    $cloudItem = Find-InAllProcessUI $proc.Id '云同步'
                    if ($null -eq $cloudItem) { throw '未在统计页设置菜单中找到「云同步」' }
                    $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
                    $cur = $cloudItem
                    for ($i = 0; $i -lt 4 -and $null -ne $cur; $i++) {
                        $pat = $null
                        if ($cur.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$pat)) {
                            $pat.Invoke()
                            break
                        }
                        $cur = $walker.GetParent($cur)
                    }
                    $syncHwnd = Wait-WindowByTitle $proc.Id '统计云同步' 12000
                    Start-Sleep -Milliseconds 700
                    $syncRoot = Get-XamlRoot $syncHwnd

                    if (Should-Capture 'statistics-cloud-sync' 'statistics') {
                        Save-WindowShot $syncHwnd 'statistics-cloud-sync.png'
                    }
                    if (Should-Capture 'statistics-cloud-actions' 'statistics') {
                        Scroll-MainPane $syncRoot 100
                        Start-Sleep -Milliseconds 450
                        Save-WindowShot $syncHwnd 'statistics-cloud-actions.png'
                    }
                    [void][RocoScreenshotWin32]::PostMessage($syncHwnd, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero)
                    Start-Sleep -Milliseconds 500
                }
            }

            # Hotkeys page
            if (Should-Capture 'hotkeys-overview' 'hotkeys') {
                Select-Nav $mainRoot '热键'
                Save-WindowShot $mainHwnd 'hotkeys-overview.png'
            }

            # Notifications page
            if (Should-Capture 'notifications-overview' 'notifications') {
                Select-Nav $mainRoot '通知'
                Set-Expander $mainRoot 'Windows 通知' $true
                Start-Sleep -Milliseconds 450
                Save-WindowShot $mainHwnd 'notifications-overview.png'
            }

            # Logs page
            if (Should-Capture 'logs-overview' 'logs') {
                Select-Nav $mainRoot '日志'
                Start-Sleep -Milliseconds 450
                try { Invoke-ButtonByText $mainRoot '调试' } catch {}
                Start-Sleep -Milliseconds 350
                Save-WindowShot $mainHwnd 'logs-overview.png'
            }

            # Settings page
            if (Should-Capture 'settings-overview' 'settings') {
                Select-Nav $mainRoot '设置'
                Start-Sleep -Milliseconds 400
                Set-Expander $mainRoot '文件目录' $true
                Start-Sleep -Milliseconds 400
                Scroll-MainPane $mainRoot 65
                Start-Sleep -Milliseconds 350
                Save-WindowShot $mainHwnd 'settings-overview.png'
            }
        } finally {
            Stop-DemoApp $proc
        }
    }

    if ($needShinyPass) {
        & node $demoScript --out $shinyAppData --mode pending-shiny
        if ($LASTEXITCODE -ne 0) { throw "demo-settings.mjs (pending-shiny) failed" }

        $procShiny = Start-DemoApp $shinyAppData
        try {
            $mainHwnd = Wait-WindowByTitle $procShiny.Id 'RocoPilot' 20000
            Start-Sleep -Milliseconds 1200
            $mainRoot = Get-XamlRoot $mainHwnd

            Select-Nav $mainRoot '统计'
            Start-Sleep -Milliseconds 1200
            Save-CenteredDialogShot $mainHwnd 'statistics-shiny-confirm.png'
        } finally {
            Stop-DemoApp $procShiny
        }
    }

    Write-Output "DONE -> $OutputDir"
} finally {
    if (-not $KeepTemp -and (Test-Path -LiteralPath $tempRoot)) {
        $resolved = (Resolve-Path -LiteralPath $tempRoot).Path
        if ((Split-Path -Parent $resolved) -eq $tempBase -and $resolved -eq $tempRoot) {
            Remove-Item -Recurse -Force -LiteralPath $resolved -ErrorAction SilentlyContinue
        }
    }
}
