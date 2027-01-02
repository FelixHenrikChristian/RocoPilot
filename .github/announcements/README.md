# RocoPilot 软件公告源

本目录存放推送至 RocoPilot 客户端的软件公告源文件。修改本目录并推送到 `master` 分支（或在 GitHub Actions 手动运行 `Sync Announcements to R2`）后，工作流会自动校验并生成 `announcements.json` 上传至 Cloudflare R2：

```text
https://pub-749777b9646245b7bc1b15efee2b9b24.r2.dev/announcements.json
```

## 发布新公告

1. 复制本目录下的 `_template.md`，重命名为不以 `_` 开头的文件名（推荐使用日期前缀，如 `2027-01-02-s6-notice.md`）。
   - `README.md` 与所有以 `_` 开头的文件（如 `_template.md`、`_draft-xxx.md`）会被同步脚本自动忽略，不会发布到线上。
2. 填写顶部的 Frontmatter 元数据，并在 `---` 下方使用标准 Markdown 编写正文。
3. 提交并推送至 `master` 分支（提交 PR 时会自动运行语法与字段校验，合并后自动同步至 R2）。

## Frontmatter 字段说明

| 字段 | 必填 | 默认值 | 说明 |
| --- | --- | --- | --- |
| `id` | 否 | 文件名（去 `.md`） | 公告唯一 ID，客户端按 `id` 记录已读与已自动弹窗状态。若重大更新需重新弹窗提醒，请更换新 `id` |
| `title` | **是** | — | 公告标题 |
| `level` | 否 | `normal` | 公告级别：`normal`（普通，仅亮起左上角未读点与轻量提示）、`important`（重要，启动时自动弹窗）、`urgent`（紧急，启动时红色自动弹窗且按钮红点高亮） |
| `publishedAt` | **是** | — | 发布时间（ISO 8601，带时区，例如 `2027-01-02T14:00:00+08:00`） |
| `updatedAt` | 否 | 空 | 更新时间（ISO 8601，大于发布时间时在卡片顶部显示“更新于 MM-dd HH:mm”） |
| `pinned` | 否 | `false` | 是否置顶（`true` / `false`） |
| `archived` | 否 | `false` | 是否手动归档（设为 `true` 后不再触发未读，收纳至弹窗底部“历史公告”） |
| `startsAt` | 否 | 空 | 定时生效时间（未到该时间前客户端不展示） |
| `expiresAt` | 否 | 空 | 自动到期时间（到期后自动转为“历史公告”，不再触发未读或自动弹窗） |
| `minVersion` | 否 | 空 | 最低适用客户端版本（四段式，如 `0.6.0.0`） |
| `maxVersion` | 否 | 空 | 最高适用客户端版本（例如仅向旧版 `0.6.0.1` 提示已知问题，升级 `0.6.0.2` 后自动隐藏） |
| `summary` | 否 | 自动提取正文摘要 | 用于系统通知的单行简短摘要 |
| `linkText` | 否 | `查看详情` | 卡片底部快捷链接按钮文字（需配合 `linkUrl`） |
| `linkUrl` | 否 | 空 | 卡片底部快捷跳转链接（仅支持 `https://`） |

## 正文排版支持

客户端采用原生 WinUI 3 Markdown 渲染器展示公告正文，支持：

- 段落、加粗 `**重点**`、斜体 `*强调*`、行内代码 `` `Interception` ``
- 无序列表 `- 条目` 与有序列表 `1. 步骤`
- 引用提示块 `> 注意事项`
- 围栏代码块 ` ```text ... ``` `
- 安全超链接 `[文档说明](https://felixhenrikchristian.github.io/RocoPilot/document/)`

## 本地自检命令

```bash
python .github/announcements/build_feed.py --check
```

## 下线或归档公告

- **保留备查（推荐）**：将对应 `.md` 中的 `archived: true` 打开（或设置已过期的 `expiresAt`），公告会移入弹窗底部的折叠「历史公告」。
- **彻底移除**：直接删除对应的 `.md` 文件并推送至 `master`；即使本目录没有任何生效公告文件，工作流也会同步合法的空列表 JSON 清空线上公告。
