# 运行时清单契约 v1（auto-update manifest）

Loader 与发布工具共用同一份 JSON；本文件是**现行公开契约**，改动需同时更新 Loader 端解析、发布工具端生成与测试。

## 位置与传输

- 版本索引：`https://aeassist-4-1257185819.cos.ap-hongkong.myqcloud.com/AEAssist4/Release/versions.json`。
- 每个主版本一个独立前缀：`<prefix>/<version>/`，其中 `<prefix>/<version>/manifest.json` 是该版本的清单，文件 URL = 清单地址所在目录 + `files[].path`。
- 每个独立发布的可选内容包使用单独前缀：`<prefix>/modules/<id>/<version>/`，其中 `<prefix>/modules/<id>/<version>/manifest.json` 是该包的独立清单，文件 URL = 模块清单所在目录 + `files[].path`。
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
  ],
  "modules": {
    "timelines": {
      "version": "1.0.8",
      "releaseId": "8f2a1c3d4e5f6a7b",
      "displayKey": "updater.optional.timelines",
      "defaultSelected": true,
      "publishedAtUtc": "2026-12-16T06:30:00Z",
      "fileCount": 118,
      "sizeBytes": 4327922
    }
  }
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
| `modules` | 否 | 可选内容包独立频道字典（加法扩展，旧版 Loader 忽略）；键为小写 `[a-z0-9-]` 模块 ID（不可为 `core`/`resources`/`acr`/`loader`）。 |
| `modules.<id>.version` | 是 | 该可选包当前最新版本号，严格 `major.minor.patch`。 |
| `modules.<id>.releaseId` | 否 | 内容指纹；内容不变时发布工具跳过上传与递增。 |
| `modules.<id>.displayKey` | 是 | Loader 文案键，取 `Updater/loader-loc.json`。 |
| `modules.<id>.defaultSelected` | 否 | 首次安装时的推荐标记。 |
| `modules.<id>.publishedAtUtc` | 否 | ISO-8601 UTC 时间，仅诊断。 |
| `modules.<id>.fileCount` / `sizeBytes` | 否 | 列表展示规模；Loader 下载以模块清单内 `files[]` 为准。 |

发布工具滚动保留最近 3 个主版本以及每个独立模块最近的 3 个版本；更旧的版本目录会被删除。

当 `versions.json` 中存在 `modules.<id>` 时，Loader 优先拉取 `<prefix>/modules/<id>/<version>/manifest.json` 巡检与下载该可选包（且要求清单仅含该模块自身文件、不可包含 `loader`）；缺失该键时回退到所选 Core 版本清单内的 `optionalModules`（完全兼容旧版索引）。

## 版本清单 `manifest.json`

```json
{
  "schemaVersion": 1,
  "releaseVersion": "1.0.2",
  "releaseId": "1.0.2",
  "generatedAtUtc": "2026-12-12T06:30:00Z",
  "files": [
    { "path": "Core/AEAssist4.dll", "module": "core", "size": 12345678, "sha256": "ab12..." },
    { "path": "Timelines/_baseline/timeline-repo.json", "module": "timelines", "size": 1024, "sha256": "cd34..." },
    { "path": "TimelineSkills/cli/AEAssist4.Timeline.Validator.dll", "module": "timeline-skills", "size": 2048, "sha256": "ef56..." },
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
| `files[].module` | 否 | `core` / `resources` / `timelines` / `timeline-skills` / `acr`；缺省时按路径推断，与旧清单兼容。 |
| `files[].size` | 是 | 字节数；下载后必须一致。 |
| `files[].sha256` | 是 | 64 位小写十六进制；下载后必须一致。 |

`ACR/` 路径由 `ACR/<包目录>/<包 DLL>` 组成；包名取首段目录。含 `.acr-source.json` 的包不进入发布清单。

### 可选内容包 `optionalModules`

```json
"optionalModules": [
  { "id": "timelines", "displayKey": "updater.optional.timelines", "defaultSelected": true, "fileCount": 118, "sizeBytes": 4327922 },
  { "id": "timeline-skills", "displayKey": "updater.optional.timelineSkills", "defaultSelected": false, "fileCount": 90, "sizeBytes": 29883288 }
]
```

| 字段 | 必填 | 说明 |
|---|---|---|
| `optionalModules[].id` | 是 | 与 `files[].module` 对应；小写字母/数字/连字符，不得为 `core` / `resources`（永远必需）。 |
| `optionalModules[].displayKey` | 是 | Loader 文案键，取 `Updater/loader-loc.json`。 |
| `optionalModules[].defaultSelected` | 是 | 首次安装时的默认勾选状态。 |
| `optionalModules[].fileCount` / `sizeBytes` | 是 | 发布时统计的规模，仅用于版本选择窗口展示。 |

- 每个可选内容包在 Loader 中独立管理（各自展示已装版本与体积，并支持独立安装、更新、修复与卸载），操作只影响对应 `module` 的受管文件。
- 已安装的可选包版本持久化在 `runtime-state.json` 的 `moduleVersions`（同时保留 `enabledOptionalModules` 兼容字段）；本地已存在该包文件但无 `moduleVersions` 记录时，按当前 `releaseVersion` 迁移展示。`defaultSelected` 用作 UI 上的推荐标记。
- 清单没有 `optionalModules`（旧清单）时所有条目都按必需下载，行为与旧版一致。
- 每个声明的包必须在 `files` 中至少出现一次（`fileCount > 0` 时），空包声明会被拒绝。

### Loader 自举更新包 `loader`

为兼容存量旧版 Loader（旧版会拒绝 `files[]` 中出现 `AEAssist4.Loader*`），Loader 自身文件放在独立顶层加法字段 `loader` 中：

```json
"loader": {
  "version": "1.0.5",
  "files": [
    { "path": "Loader/AEAssist4.Loader.dll", "module": "loader", "size": 246272, "sha256": "..." },
    { "path": "Loader/AEAssist4.Loader.json", "module": "loader", "size": 519, "sha256": "..." }
  ]
}
```

- `loader.version` 为 `major.minor.patch`；新 Loader 仅当 `loader.version` 严格高于当前运行中 Loader 的 `AssemblyMetadata("LoaderReleaseVersion")` 时执行单向升级（永不降级）。
- `loader.files[].path` 仅允许 `Loader/AEAssist4.Loader.dll`、`Loader/AEAssist4.Loader.json`、`Loader/AEAssist4.Loader.deps.json`、`Loader/AEAssist4.Loader.pdb` 与单层 `Loader/images/<file>`，且必须包含 `Loader/AEAssist4.Loader.dll`；文件落盘到 Loader 根目录（剥离 `Loader/` 前缀）。

## 兼容与扩展

- **新增字段是兼容的**：旧 Loader 反序列化时忽略未知字段；`module` 等新字段不要求旧清单具备。
- 任何不兼容变更必须升 `schemaVersion`（Loader 拒绝非 1），并同步发布工具。
- `files` 允许空数组（空发布），但发布工具在全部被忽略时给出警告。
- 旧版根目录 `manifest.json` 不再由 Loader 读取；配置里的旧 `manifestUrl` 会迁移为 `versions.json` 地址。

## 发布顺序与一致性

发布工具按以下顺序写 COS，保证任意时刻索引引用的版本都已完整存在：

1. 上传 `<version>/` 下 `files` 中新增/变化的普通对象（4 并发，单个失败重试 3 次）；若本次同步了独立可选包，先上传 `modules/<id>/<modVer>/` 下变更文件与 `modules/<id>/<modVer>/manifest.json`。
2. 上传 `<version>/manifest.json`（仅独立模块发布时跳过此步）。
3. 上传新的 `versions.json`（原子切换点，主版本与独立模块均已就绪后才切换索引）。
4. 删除被 trim 掉的旧主版本目录与旧模块版本目录（各保留最近 3 个）。
5. 删除本版本目录（及本次发布的模块版本目录）内不再被清单引用的陈旧文件（`--keep-stale` 可跳过）。

Loader 只读 `versions.json`、选中主版本的 `manifest.json` 与 `modules.<id>` 对应的模块清单，因此中途失败不会看到半成品版本；已上传但未被索引/清单引用的对象可被下次发布清理。
