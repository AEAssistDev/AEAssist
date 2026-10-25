# codemap MCP 服务

给 agent 用的「先看地图、再按 `file:line` 读」工具。它现在是一个标准的 **MCP stdio 服务**，
不是 DSH 插件：

- **harness 启动时自动加载**：profile 的 `cordis.patch.yml` 里一条 `@deepseek-ai/dsh-mcp-client`
  条目，由 MCP 客户端在启动阶段拉起 `server.mjs`；不需要手动开进程。
- **改代码后自动增量更新**：服务进程内用 `fs.watch` 盯住仓库，防抖后按 `mtime + size`
  只重解析变了的文件，并重写一份 `CODE_MAP.md` 总览。
- **工具名**：MCP 原始名 `codemap`，模型看到的公开名是 `mcp__codemap__codemap`（8 个 op）。

## 为什么从插件改成 MCP

插件版把索引、watch、工具注册塞进 harness 进程，工具名是裸 `codemap`。改成 MCP 后：

- 索引与 watch 有自己的进程，崩溃/重连由 MCP 客户端管，不再和 harness 的 HMR 生命周期耦合；
- 服务只依赖 Node 标准库，不依赖 DSH 的 `ctx.tools` / `Config` / `configEditor`；
- 同一个服务可以给任何 MCP 客户端用，不再绑定 DSH 插件 API；
- 代价是工具名多一层 `mcp__codemap__` 前缀，并且参数改为写在配置文件里（见下）。

## 安装（一次）

在 profile 的 `cordis.patch.yml` 里插入一条（或直接跑安装脚本）：

```yaml
- insert:
    - id: codemap-mcp
      name: '@deepseek-ai/dsh-mcp-client'
      config:
        serverName: codemap
        transport: stdio
        command: node
        args:
          - G:/Work/AEAssist4/.dsh/codemap-mcp/server.mjs
        cwd: G:/Work/AEAssist4
        toolCallTimeoutMs: 120000
        failOnStartupError: false
```

```powershell
pwsh -File .dsh/codemap-mcp/install.ps1                  # PowerShell 7
powershell -ExecutionPolicy Bypass -File .dsh/codemap-mcp/install.ps1   # Windows PowerShell 5.1
pwsh -File .dsh/codemap-mcp/install.ps1 -Profile <dir>   # 指定 profile
```

脚本只维护 `# >>> codemap-mcp >>>` 标记块，重复运行不会叠加。**旧的 `dsh-codemap` 插件条目要先删掉**
（连同 `node_modules\dsh-codemap` junction）：两者会各自 watch 并写同一份索引与地图，重复干活还可能互相覆盖。
装好后重启 harness；MCP 客户端会在首个 turn 之前连接并发现工具。

## 自动加载与自动刷新

启动链路：

1. harness 启动 → `dsh-mcp-client` 用配置的 `command/args/cwd` 拉起 `server.mjs`；
2. MCP 客户端先做版本协商探测（只发 `server/discover`）。本服务对它回 `METHOD_NOT_FOUND`，
   SDK 自动回退到 2025-era 的 `initialize`；探测进程**不会**建索引（`initialize` 才启动服务）；
3. 正式进程收到 `initialize` 后挂 `fs.watch`，并在后台对齐全量一次（补上停机期间的改动）；
4. 之后文件事件 → 防抖 → 增量重建 → 重写 `.dsh/codemap/CODE_MAP.md`。

刷新细节：

- **增量**：`mtime + size` 没变的文件直接复用上次解析结果（`lib/indexer.js:447`）；
- **防抖 + 合并**：默认 3000 ms，连续保存合成一次；重建期间再来事件会在本轮结束后补一轮；
- **不自激**：`.git` / `bin` / `obj` / `node_modules` / `Output` / `artifacts` / `.dsh` / `packages`
  和临时文件后缀都在忽略名单里，`dotnet build` 与写索引不会触发重建（`lib/watch.js:13`）；
- **工具调用兜底**：`maxAgeMs` 默认 0，每次工具调用都做一次增量校验（扫目录 + `stat`，
  没变的文件不重解析），所以即使 `fs.watch` 漏事件也不会读到旧索引（`lib/watch.js:183`）。
  本仓库约 965 个文件时，这次校验实测 ~70–110 ms；想省这点开销可把 `maxAgeMs` 调到 `120000`；
- **地图不白写**：只有解析过新文件、文件数变化、首次启动或配置重载时才重写 `CODE_MAP.md`
  （`lib/watch.js:46`），普通的无变化查询不会重写文件；
- **单进程**：watch 挂在 MCP 服务进程上，进程退出（harness 关闭、插件重载、崩溃重连）即释放。

## 工具的 8 个 op

调用方式是 MCP 的 `tools/call`，模型侧名称为 `mcp__codemap__codemap`：

| op | 用途 | 典型参数 |
|---|---|---|
| `map` | 目录结构 + 文件量 + 该目录的顶层类型 | `{op:"map", path:"src/AEAssist4", depth:2}` |
| `outline` | 单文件符号树（行号 + 签名） | `{op:"outline", path:"src/AEAssist4/App.cs"}` |
| `find` | 按名字找定义，可 `/正则/` | `{op:"find", query:"Scheduler", kind:"type"}` |
| `read` | 按符号取源码（用索引里的起止行切） | `{op:"read", name:"AEAssist4.App.Loc"}` |
| `refs` | 标识符出现位置（词法级，按文件聚合） | `{op:"refs", name:"ServiceRegistrar"}` |
| `stats` | 仓库规模、最大文件、工程引用图 | `{op:"stats"}` |
| `index` | 增量校验；`force:true` 全量重解析并重写 `CODE_MAP.md` | `{op:"index", force:true}` |
| `config` | 读/改服务参数 | `{op:"config", action:"set", key:"debounceMs", value:"5000"}` |

`root` 参数可以临时换一个仓库；不传就用服务配置的 `root`。

需要**完整重建**（索引格式升级、怀疑缓存坏了、或者就是想从头来一遍）时调用
`{op:"index", force:true}`：全部文件重新解析（`reused=0`）并重写 `CODE_MAP.md`；不带 `force`
的 `op=index` 只是做一次增量校验。

## 静态地图

`.dsh/codemap/CODE_MAP.md` 只有一份，内容是**总览**：工程表、顶层目录、语言分布、最大的 12 个文件。
逐文件/逐目录的符号不再落到静态文件——那部分正是 MCP 工具按需回答的东西：

- `op=map path=<目录>`：目录结构、文件量、顶层类型；
- `op=outline path=<文件>`：单文件符号与起止行；
- `op=read name=<符号>`：直接取源码。

旧的按目录拆页（`.dsh/codemap/map/**/_index.md`）会被自动清掉，连同变空的目录。

## 参数

配置文件是 `<root>/.dsh/codemap/config.json`（生成物，已 gitignore）。优先级：
`DEFAULTS` < CLI/env（安装时的默认值）< 配置文件里显式写下的键（`lib/config.js:15`、`lib/config.js:144`）。

| 键 | 默认 | 说明 |
|---|---|---|
| `root` | CLI/cwd | 要索引/监视的仓库根 |
| `watch` | `true` | 关掉就只按需索引 |
| `debounceMs` | `3000` | 变动后静默多久再重建 |
| `dirs` | `[]` | 只监视这些子目录（相对 `root`）；空 = 整个仓库 |
| `autoExport` | `true` | 重建后是否重写 `CODE_MAP.md` |
| `exportDir` | `.dsh/codemap` | `CODE_MAP.md` 输出目录（相对 `root`） |
| `maxAgeMs` | `0` | 工具调用前允许复用内存索引的时长；0 = 每次都做增量校验 |

改参数有三种方式：

1. 跟 agent 说，让它调 `{op:"config", action:"set", key:"debounceMs", value:"5000"}`；
2. 直接改 `.dsh/codemap/config.json`，服务监听该文件，保存后自动重读并重挂监听；
3. 改 profile 里 MCP 条目的 `args`（`--debounce-ms`、`--no-watch`、`--export-dir`、
   `--max-age-ms`、`--dirs a,b` 等），重启 harness。

`config set` 会把值写回 `.dsh/codemap/config.json` 并立即应用（`server.mjs:196`）。

## 协议与排查

- 走 MCP 2025-era 的 `initialize` 握手；客户端给 2024-11-05 / 2025-03-26 / 2025-06-18 /
  2025-11-25 就原样回，否则回 `2025-11-25`（`server.mjs:25`、`server.mjs:138`）。
- 客户端先探测 2026-07-28 的 `server/discover` 时，本服务回 `-32601 Method not found`，
  SDK 会按“旧版服务”回退（`server.mjs:248` 附近的分派）。
- 工具执行失败走 `isError: true` 的文本结果，模型看得到原因；协议/参数错误才走 JSON-RPC error。
- **stdout 只写 JSON-RPC**；日志一律走 stderr（`[codemap] ...`），排查时看 harness 的插件/进程日志。

离线自检（不需要 DSH）：

```powershell
node .dsh/codemap-mcp/selftest.mjs
```

它会在临时目录里真起两个服务，覆盖 `server/discover` 回退、`initialize`、`tools/list`、
`find`/`stats`/`config`、以及“改文件后不调工具、只靠 watcher 重建索引（含删除）”。

> 改 `.dsh/codemap-mcp/` 自己的代码不会热更新：MCP 进程已经加载了旧模块。改完先跑自检，
> 再重启 harness（或在 profile 里停用/启用 `codemap-mcp` 条目）让进程重连。

## 目录与源码

```
.dsh/codemap-mcp/
├── server.mjs        # MCP stdio 入口：JSON-RPC 分派、工具定义、配置热重载
├── lib/config.js     # 默认值、CLI/env、配置文件读写
├── lib/watch.js      # fs.watch + 防抖 + 串行重建 + 地图导出
├── lib/indexer.js    # C#/Markdown/JS 解析、增量索引、各 op 查询
├── lib/export.js     # 索引 → 单文件 CODE_MAP.md 总览
├── selftest.mjs      # 协议 + 索引 + watch 自检
├── install.ps1       # 往 profile patch 写幂等标记块
└── package.json
```

| 位置 | 职责 |
|---|---|
| `server.mjs:29` | 工具 schema（8 个 op） |
| `server.mjs:102` | `initialize` 后创建索引服务 |
| `server.mjs:138` | 旧版协议协商与 `capabilities.tools` |
| `server.mjs:157` | 工具调用：`config`/`index` 分派 + 确保索引新鲜 + `runOp` |
| `server.mjs:248` | JSON-RPC 分派（`server/discover` 落到 `-32601`） |
| `lib/watch.js:46` | 单轮重建：增量索引 + 按需重写 `CODE_MAP.md` |
| `lib/watch.js:100` | 重建串行链 |
| `lib/watch.js:131` | `fs.watch` 挂载与忽略过滤 |
| `lib/watch.js:183` | 工具调用前的 `ensureFresh` |
| `lib/indexer.js:447` | `mtime + size` 增量构建 |
| `lib/indexer.js:522` | 内存索引复用与刷新 |
| `lib/export.js:73` | 单文件 `CODE_MAP.md` 总览导出 |

## 与插件版的差别

| | 插件版（已删） | MCP 版（本目录） |
|---|---|---|
| 工具名 | `codemap` | `mcp__codemap__codemap` |
| 入口 | DSH `ctx.tools.register` | MCP stdio JSON-RPC |
| 启动 | profile 里 `name: dsh-codemap` 的插件行 | profile 里 `@deepseek-ai/dsh-mcp-client` 的 stdio 条目 |
| 参数 | 插件 `Config` + `configEditor` | `.dsh/codemap/config.json` + `op=config` |
| 刷新 | 插件进程内 `fs.watch` | MCP 服务进程内 `fs.watch` |
| 日志 | DSH 插件日志 | stderr（`[codemap] ...`） |



