# RocoPilot Kachina Package

This folder builds the unified Kachina offline installer (`RocoPilot.Install.exe`) and updater / online installer (`RocoPilot.update.exe`) for RocoPilot.

## Locked Kachina Installer Version

The upstream `YuehaiTeam/kachina-installer` version, download URL, and SHA-256 checksum are pinned in `update/kachina-version.json`.

- `update/build-kachina.ps1` automatically downloads `kachina-builder.exe` on first run and verifies its SHA-256 checksum against `kachina-version.json`.
- If the local cached `kachina-builder.exe` does not match the pinned hash (for example after merging an upgrade PR), the script automatically re-downloads the locked version.
- Both `RocoPilot.update.exe` and `RocoPilot.Install.exe` are packed with the same icon (`RocoPilot/Assets/RocoPilot-Install.ico`) and transparent left cover (`update/theme/installer-cover.webp`) so self-updating stays consistent; pass `-IconPath` or `-ThemePath` to override locally.
- `.github/workflows/update-kachina.yml` checks upstream releases daily (and can be triggered manually via `workflow_dispatch`). When a newer version is published, it verifies a full Windows packaging build first and then opens or updates a PR against `master`.
  - Repository setting required once: **Settings → Actions → General → Workflow permissions → Allow GitHub Actions to create and approve pull requests**.

## Usage

Default source:

```powershell
https://github.com/FelixHenrikChristian/RocoPilot/releases/latest/download/RocoPilot.Install.exe
```

Build both updater and offline installer (same single entry point used by CI):

```powershell
.\update\build-kachina.ps1
```

Build only the updater / online installer:

```powershell
.\update\build-kachina.ps1 -UpdaterOnly
```

Use an existing publish directory:

```powershell
.\update\build-kachina.ps1 -SkipPublish -PublishDir .\path\to\publish
```

Reuse an already built updater when packing the offline installer:

```powershell
.\update\build-kachina.ps1 -SkipPublish -PublishDir .\path\to\publish -SkipUpdaterBuild
```

Add a Cloudflare/R2 source:

```powershell
.\update\build-kachina.ps1 -CloudflareInstallerUrl "https://pub-749777b9646245b7bc1b15efee2b9b24.r2.dev/RocoPilot.Install.exe"
```

You can also set `ROCO_KACHINA_CLOUDFLARE_URL` instead of passing the parameter. To temporarily test another Kachina release without editing `kachina-version.json`, pass `-KachinaVersion <tag>` (or `-KachinaVersion latest`) and `-SkipHashCheck` (or `-KachinaBuilderSha256 <hash>`).

## Release & R2 Sync

GitHub Actions reads the release version from `RocoPilot/RocoPilot.csproj`. Tag-triggered release runs still verify that the `v*` tag matches the project version.

The `.github/workflows/sync-release-metadata.yml` workflow uploads published release assets and metadata to Cloudflare R2:

- `RocoPilot.Install.exe`
- `latest.json`

The fixed R2 public URL is:

```text
https://pub-749777b9646245b7bc1b15efee2b9b24.r2.dev
```

The app still checks GitHub Releases first. If the GitHub API request fails, it reads update metadata from the fixed fallback URL in `RocoPilot/appsettings.json`:

```text
https://pub-749777b9646245b7bc1b15efee2b9b24.r2.dev/latest.json
```

If the R2 public domain, account, or bucket changes, update `.github/workflows/release.yml`, `.github/workflows/sync-release-metadata.yml`, `.github/workflows/update-kachina.yml`, `website/.vuepress/components/DownloadCenter.vue`, and `RocoPilot/appsettings.json`.

`latest.json` uses the same fields consumed from the GitHub release API:

```json
{
  "tag_name": "v0.5.1.2",
  "name": "RocoPilot 0.5.1.2",
  "body": "Release notes in Markdown",
  "published_at": "2026-06-08T00:00:00Z",
  "html_url": "https://github.com/FelixHenrikChristian/RocoPilot/releases/tag/v0.5.1.2"
}
```

Generated files are intentionally ignored by git:

- `RocoPilot.update.exe`
- `RocoPilot.Install.exe`
- `metadata.json`
- `hashed/`
- `publish/`
- `kachina-builder.exe`
- `.kachina.config.effective.json`
