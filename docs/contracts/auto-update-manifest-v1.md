# 运行时清单契约 v1（auto-update manifest）

Loader 与发布工具共用同一份 JSON；本文件是**现行公开契约**，改动需同时更新 Loader 端解析、发布工具端生成与测试。

## 位置与传输

- 版本索引：`https://aeassist-4-1257185819.cos.ap-hongkong.myqcloud.com/AEAssist4/Release/versions.json`。
- 每个版本一个独立前缀：`<prefix>/<version>/`，其中 `<prefix>/<version>/manifest.json` 是该版本的清单，文件 URL = 清单地址所在目录 + `files[].path`。
- 版本号必须是 `major.minor.patch`（`1.0.0`、`1.0.1`），排序按数字段比较。
- 仅 HTTPS；`path` 以 `/` 分隔，不得以 `/` 开头、不得含 `..`、`:`、`\`、空段。Loader 下载 URL 逐段 URL 编码。
- `Content-Type` 建议 `application/json`；Loader 接受任意内容类型但限制索引 256 KiB、单版本清单 8 MiB。

## 版本索引 `versions.json`

```json
{
  "schemaVersion": 1,
  "latest": "1.0.2",
  "versions": [
    {
      "version": "1.0.2",
      "releaseId": "1.0.2",
      "publishedAtUtc": "2026-12-12T06:30:00Z",
      "fileCount": 495,
      "totalBytes": 150000000
    },
    {
      "version": "1.0.1",
      "releaseId": "1.0.1",
      "publishedAtUtc": "2026-12-11T06:30:00Z",
      "fileCount": 494,
      "totalBytes": 149000000
    }
  ]
}
```

| 字段 | 必填 | 说明 |
|---|---|---|
| `schemaVersion` | 是 | 恒为 `1`；Loader 只接受 `1`。 |
| `latest` | 是 | 必须出现在 `versions` 中；Loader 默认选中它。 |
| `versions` | 是 | 非空，最多 20 项；每项 `version` 唯一且严格 `major.minor.patch`；Loader 按版本号降序排序。 |
| `versions[].releaseId` | 否 | 版本内清单的发布标识，仅诊断。 |
| `versions[].publishedAtUtc` | 否 | ISO-8601 UTC 时间，仅诊断。 |
| `versions[].fileCount` / `totalBytes` | 否 | 列表展示用；Loader 不以此计算下载量。 |

发布工具滚动保留最近 3 个版本，因此线上 `versions.json` 通常只有 3 项；更旧的版本目录会被删除。

## 版本清单 `manifest.json`

```json
{
  "schemaVersion": 1,
  "releaseVersion": "1.0.2",
  "releaseId": "1.0.2",
  "generatedAtUtc": "2026-12-12T06:30:00Z",
  "files": [
    { "path": "Core/AEAssist4.dll", "module": "core", "size": 12345678, "sha256": "ab12..." },
    { "path": "Resources/loc/zh-CN.dat", "module": "resources", "size": 1024, "sha256": "cd34..." },
    { "path": "TimelineSkills/tools/cli/TimelineCli", "module": "timeline-skills", "size": 2048, "sha256": "ef56..." },
    { "path": "ACR/BardAI/BardAI.dll", "module": "acr", "size": 8192, "sha256": "0123..." }
  ]
}
```

### 字段

| 字段 | 必填 | 说明 |
|---|---|---|
| `schemaVersion` | 是 | 恒为 `1`；Loader 只接受 `1`。 |
| `releaseVersion` | 是 | 必须等于所在目录的 `<version>`；Loader 会校验。 |
| `releaseId` | 是 | 当前发布标识；Loader 用于备份目录名。 |
| `generatedAtUtc` | 是 | ISO-8601 UTC 时间，仅诊断。 |
| `files[].path` | 是 | 相对版本目录的 `/` 路径；重复即整单拒绝。 |
| `files[].module` | 否 | `core` / `resources` / `timeline-skills` / `acr`；缺省时按路径推断，与旧清单兼容。 |
| `files[].size` | 是 | 字节数；下载后必须一致。 |
| `files[].sha256` | 是 | 64 位小写十六进制；下载后必须一致。 |

`ACR/` 路径由 `ACR/<包目录>/<包 DLL>` 组成；包名取首段目录。含 `.acr-source.json` 的包不进入发布清单。

## 兼容与扩展

- **新增字段是兼容的**：旧 Loader 反序列化时忽略未知字段；`module` 等新字段不要求旧清单具备。
- 任何不兼容变更必须升 `schemaVersion`（Loader 拒绝非 1），并同步发布工具。
- `files` 允许空数组（空发布），但发布工具在全部被忽略时给出警告。
- 旧版根目录 `manifest.json` 不再由 Loader 读取；配置里的旧 `manifestUrl` 会迁移为 `versions.json` 地址。

## 发布顺序与一致性

发布工具按以下顺序写 COS，保证任意时刻索引引用的版本都已完整存在：

1. 上传 `<version>/` 下 `files` 中新增/变化的普通对象（4 并发，单个失败重试 3 次）。
2. 上传 `<version>/manifest.json`。
3. 上传新的 `versions.json`（原子切换点，已 trim 到最近 3 个版本）。
4. 删除被 trim 掉的旧版本目录。
5. 删除本版本目录内不再被清单引用的陈旧文件（`--keep-stale` 可跳过）。

Loader 只读 `versions.json` 与选中版本的 `manifest.json`，因此中途失败不会看到半成品版本；已上传但未被索引/清单引用的对象可被下次发布清理。
