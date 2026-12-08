[CmdletBinding()]
param(
    [string]$Version,

    [ValidateSet("win-x64")]
    [string]$Runtime = "win-x64",

    [ValidateSet("x64")]
    [string]$Platform = "x64",

    [int]$CompressionThreads = 8,

    [string]$GitHubInstallerUrl = $env:ROCO_KACHINA_GITHUB_URL,

    [string]$CloudflareInstallerUrl = $env:ROCO_KACHINA_CLOUDFLARE_URL,

    [string]$KachinaVersion = $env:KACHINA_VERSION,

    [string]$KachinaBuilderUrl = $env:KACHINA_BUILDER_URL,

    [string]$KachinaBuilderSha256 = $env:KACHINA_BUILDER_SHA256,

    [string]$IconPath,

    [string]$ThemePath,

    [string]$PublishDir,

    [switch]$ForceDownloadBuilder,

    [switch]$SkipHashCheck,

    [switch]$SkipPublish,

    [switch]$UpdaterOnly,

    [switch]$SkipUpdaterBuild
)

$ErrorActionPreference = "Stop"

$updateDir = $PSScriptRoot
$repoRoot = Split-Path $updateDir -Parent
$project = Join-Path $repoRoot "RocoPilot\RocoPilot.csproj"
$versionManifestPath = Join-Path $updateDir "kachina-version.json"
$configTemplate = Join-Path $updateDir "kachina.config.json"
$effectiveConfig = Join-Path $updateDir ".kachina.config.effective.json"
$builder = Join-Path $updateDir "kachina-builder.exe"
if ([string]::IsNullOrWhiteSpace($PublishDir)) {
    $publishDir = Join-Path $updateDir "publish"
}
else {
    $publishDir = [System.IO.Path]::GetFullPath((Join-Path (Get-Location) $PublishDir))
}
$metadata = Join-Path $updateDir "metadata.json"
$hashedDir = Join-Path $updateDir "hashed"
$updater = Join-Path $updateDir "RocoPilot.update.exe"
$installer = Join-Path $updateDir "RocoPilot.Install.exe"

if ([string]::IsNullOrWhiteSpace($IconPath)) {
    $icon = Join-Path $repoRoot "RocoPilot\Assets\RocoPilot-Install.ico"
}
else {
    $icon = [System.IO.Path]::GetFullPath((Join-Path (Get-Location) $IconPath))
}

if ([string]::IsNullOrWhiteSpace($ThemePath)) {
    $theme = Join-Path $updateDir "theme\installer-cover.webp"
}
else {
    $theme = [System.IO.Path]::GetFullPath((Join-Path (Get-Location) $ThemePath))
}

function ConvertTo-CmdArgument {
    param([string]$Value)

    return '"' + $Value.Replace('"', '""') + '"'
}

function Invoke-KachinaBuilder {
    param(
        [string]$Description,
        [string[]]$Arguments
    )

    $commandLine = (
        @($builder) + $Arguments |
            ForEach-Object { ConvertTo-CmdArgument ([string]$_) }
    ) -join " "

    Write-Host $Description
    Write-Host "> $commandLine"
    & $env:ComSpec /d /s /c $commandLine
    if ($LASTEXITCODE -ne 0) {
        throw "$Description failed with exit code $LASTEXITCODE."
    }
}

function Unblock-Executable {
    param([string]$Path)

    if (-not (Test-Path $Path)) {
        return
    }

    try {
        Unblock-File -LiteralPath $Path -ErrorAction SilentlyContinue
        Remove-Item -LiteralPath $Path -Stream SmartScreen -Force -ErrorAction SilentlyContinue
    }
    catch {
        Write-Warning "Could not remove Windows download markers from '$Path': $($_.Exception.Message)"
    }
}

function Get-RocoPilotVersion {
    [xml]$projectXml = Get-Content $project -Raw -Encoding UTF8
    $versionNode = $projectXml.Project.PropertyGroup |
        Where-Object { $_.Version } |
        Select-Object -First 1

    if ($null -eq $versionNode -or [string]::IsNullOrWhiteSpace($versionNode.Version)) {
        throw "Version was not provided and could not be read from '$project'."
    }

    return [string]$versionNode.Version
}

function Resolve-KachinaBuilderSpec {
    if (-not (Test-Path $versionManifestPath)) {
        throw "Kachina version manifest was not found at '$versionManifestPath'."
    }

    $manifest = Get-Content $versionManifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
    $repository = [string]$manifest.repository
    $assetName = if ([string]::IsNullOrWhiteSpace($manifest.assetName)) { "kachina-builder.exe" } else { [string]$manifest.assetName }
    $resolvedVersion = [string]$manifest.version
    $resolvedUrl = [string]$manifest.downloadUrl
    $resolvedSha256 = [string]$manifest.sha256

    if (-not [string]::IsNullOrWhiteSpace($KachinaBuilderUrl)) {
        $resolvedVersion = if ([string]::IsNullOrWhiteSpace($KachinaVersion)) { "custom" } else { $KachinaVersion }
        $resolvedUrl = $KachinaBuilderUrl
        $resolvedSha256 = $KachinaBuilderSha256
    }
    elseif (-not [string]::IsNullOrWhiteSpace($KachinaVersion) -and $KachinaVersion -ne $resolvedVersion) {
        $resolvedVersion = $KachinaVersion
        if ($KachinaVersion -eq "latest") {
            $resolvedUrl = "https://github.com/$repository/releases/latest/download/$assetName"
        }
        else {
            $resolvedUrl = "https://github.com/$repository/releases/download/$KachinaVersion/$assetName"
        }
        $resolvedSha256 = $KachinaBuilderSha256
    }
    elseif (-not [string]::IsNullOrWhiteSpace($KachinaBuilderSha256)) {
        $resolvedSha256 = $KachinaBuilderSha256
    }

    if ([string]::IsNullOrWhiteSpace($resolvedUrl)) {
        throw "Kachina builder download URL could not be resolved from '$versionManifestPath'."
    }

    return [pscustomobject]@{
        Repository = $repository
        Version = $resolvedVersion
        Url = $resolvedUrl
        Sha256 = if ([string]::IsNullOrWhiteSpace($resolvedSha256)) { $null } else { $resolvedSha256.Trim().ToLowerInvariant() }
    }
}

function Get-FileSha256Lower {
    param([string]$Path)

    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}

function Ensure-KachinaBuilder {
    $spec = Resolve-KachinaBuilderSpec
    $needsDownload = $ForceDownloadBuilder -or (-not (Test-Path $builder))

    if (-not $needsDownload -and -not $SkipHashCheck -and $null -ne $spec.Sha256) {
        $existingHash = Get-FileSha256Lower $builder
        if ($existingHash -ne $spec.Sha256) {
            Write-Host "Cached kachina-builder.exe hash ($existingHash) does not match locked version $($spec.Version) ($($spec.Sha256)); re-downloading..."
            $needsDownload = $true
        }
    }

    if ($needsDownload) {
        $tempBuilder = "$builder.download"
        Remove-Item $tempBuilder -Force -ErrorAction SilentlyContinue
        Write-Host "Downloading kachina-builder.exe ($($spec.Version)) from $($spec.Url)"
        try {
            Invoke-WebRequest -Uri $spec.Url -OutFile $tempBuilder -Headers @{ "User-Agent" = "RocoPilot" }
        }
        catch {
            Remove-Item $tempBuilder -Force -ErrorAction SilentlyContinue
            throw "Failed to download kachina-builder.exe ($($spec.Version)) from '$($spec.Url)'. Details: $($_.Exception.Message)"
        }

        if (-not (Test-Path $tempBuilder)) {
            throw "kachina-builder.exe download did not create '$tempBuilder'."
        }

        if (-not $SkipHashCheck -and $null -ne $spec.Sha256) {
            $downloadedHash = Get-FileSha256Lower $tempBuilder
            if ($downloadedHash -ne $spec.Sha256) {
                Remove-Item $tempBuilder -Force -ErrorAction SilentlyContinue
                throw "SHA-256 mismatch for kachina-builder.exe ($($spec.Version)): expected '$($spec.Sha256)', got '$downloadedHash'."
            }
        }

        Move-Item -LiteralPath $tempBuilder -Destination $builder -Force
    }

    Unblock-Executable $builder
    $activeHash = Get-FileSha256Lower $builder
    Write-Host "Using Kachina Builder $($spec.Version) (SHA-256: $activeHash)"
}

function New-EffectiveConfig {
    $githubUrl = $GitHubInstallerUrl
    if ([string]::IsNullOrWhiteSpace($githubUrl)) {
        $githubUrl = "https://github.com/FelixHenrikChristian/RocoPilot/releases/latest/download/RocoPilot.Install.exe"
    }

    $config = Get-Content $configTemplate -Raw -Encoding UTF8 | ConvertFrom-Json
    $sources = @(
        [pscustomobject]@{
            id = "github"
            name = "GitHub"
            uri = $githubUrl
        }
    )

    if (-not [string]::IsNullOrWhiteSpace($CloudflareInstallerUrl)) {
        $sources += [pscustomobject]@{
            id = "cloudflare"
            name = "Cloudflare"
            uri = $CloudflareInstallerUrl
        }
    }

    $config.source = $sources
    $json = $config | ConvertTo-Json -Depth 8
    $utf8NoBom = New-Object System.Text.UTF8Encoding $false
    [System.IO.File]::WriteAllText($effectiveConfig, $json, $utf8NoBom)

    return $effectiveConfig
}

function Get-CommonPackArguments {
    $argsList = @("--icon", $icon)
    if (-not [string]::IsNullOrWhiteSpace($theme)) {
        $argsList += @("-t", $theme)
    }
    return $argsList
}

if (-not (Test-Path $project)) {
    throw "Project file was not found at '$project'."
}

if (-not (Test-Path $icon)) {
    throw "Installer icon was not found at '$icon'."
}

if (-not [string]::IsNullOrWhiteSpace($theme) -and -not (Test-Path $theme)) {
    throw "Installer theme was not found at '$theme'."
}

if ([string]::IsNullOrWhiteSpace($Version)) {
    $Version = Get-RocoPilotVersion
}

Ensure-KachinaBuilder
$config = New-EffectiveConfig
$commonPackArgs = Get-CommonPackArguments

if ($SkipUpdaterBuild) {
    if (-not (Test-Path $updater)) {
        throw "Updater was not found at '$updater'. Run without -SkipUpdaterBuild first."
    }

    Unblock-Executable $updater
    Write-Host "Using existing Kachina updater: $updater"
}
else {
    Remove-Item $updater -Force -ErrorAction SilentlyContinue
    Invoke-KachinaBuilder "Building Kachina updater..." (@(
        "pack",
        "-c",
        $config,
        "-o",
        $updater
    ) + $commonPackArgs)
    if (-not (Test-Path $updater)) {
        throw "kachina-builder pack for updater completed but '$updater' was not created."
    }
}

if ($UpdaterOnly) {
    Write-Host "Updater created: $updater"
    return
}

if (-not $SkipPublish) {
    Write-Host "Publishing RocoPilot $Version ($Runtime)..."
    Remove-Item $publishDir -Recurse -Force -ErrorAction SilentlyContinue
    dotnet publish $project `
        -c Release `
        -r $Runtime `
        --self-contained true `
        -p:Platform=$Platform `
        -p:WindowsPackageType=None `
        -p:PublishProfile= `
        -o $publishDir

    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed with exit code $LASTEXITCODE."
    }
}

if (-not (Test-Path $publishDir)) {
    throw "Publish directory was not found at '$publishDir'. Run without -SkipPublish or create it first."
}

Remove-Item $metadata -Force -ErrorAction SilentlyContinue
Remove-Item $hashedDir -Recurse -Force -ErrorAction SilentlyContinue
Invoke-KachinaBuilder "Generating Kachina metadata and hashed payload..." @(
    "gen",
    "-j",
    $CompressionThreads,
    "-i",
    $publishDir,
    "-m",
    $metadata,
    "-o",
    $hashedDir,
    "-r",
    "RocoPilot",
    "-t",
    $Version,
    "-u",
    $updater,
    "-p",
    "RocoPilot.update.exe"
)
if (-not (Test-Path $metadata)) {
    throw "kachina-builder gen completed but '$metadata' was not created."
}
if (-not (Test-Path $hashedDir)) {
    throw "kachina-builder gen completed but '$hashedDir' was not created."
}

Remove-Item $installer -Force -ErrorAction SilentlyContinue
Invoke-KachinaBuilder "Packing Kachina offline installer..." (@(
    "pack",
    "-c",
    $config,
    "-m",
    $metadata,
    "-d",
    $hashedDir,
    "-o",
    $installer
) + $commonPackArgs)
if (-not (Test-Path $installer)) {
    throw "kachina-builder pack for installer completed but '$installer' was not created."
}

Write-Host "Kachina installer created: $installer"
