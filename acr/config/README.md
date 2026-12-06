# acr/config 数据文件约定

本目录存放门禁阈值、机制 profile 与离线搜索空间数据，数值与源码默认值同步维护。

## 文件清单

| 文件 / 目录 | 用途 |
|---|---|
| `profiles/brd-research-7x-l100.json` | 诗人 7.x 100 级机制研究 profile（由 `AcrProfilesDir` 复制到工具/测试输出的 `host-fixtures/Profiles/`） |
| `thresholds-7.5.json` | 7.5 版本 KPI 门禁阈值 |
| `fidelity-thresholds.json` | 事件级保真度门禁阈值 |
| `kpi-deviation-ledger.json` | KPI 偏差台账 |
| `fflogs-top20.json` | Top20 参考集配置 |
| `search-space.json` | 7 维标量默认搜索面（`bard-search-space-v1`，`maxRounds = 3`） |
| `search-space-burst-head.json` | 离散优化器团辅搜索面（`search run --optimizer=discrete`） |
| `search-space-burst-head-ranges.json` | CMA-ES 连续优化器团辅搜索面（`search run --optimizer=cmaes`） |

门禁数据的判据口径见 `acr/docs/combat-routine-release-baseline.md`。

## 搜索空间文件约定

- **单值钉死维必须与现行生效值一致**：`Search/SearchSpace.cs` 会将单值旋钮直接作为搜索起点取值。修改 `SchedulePlan.Default`、`BardPolicyParameters.Default` 或歌轴提前量时，需同步更新 `search-space-burst-head*.json` 中的 7 个标量单值（如 `song-cut-lead-third-ms = 9500`、`song-cut-weave-lead-ms = 800`、`burst-step-skip-grace-ms = 5000`），确保 `search run` 的 `start score` 与 `eval` 对齐。
- **两份 `burst-head` space 不可合并**：`SearchSpace` 仅支持显式 `values` 列表语法，无区间语法；未声明维由 `StrategyGenomeSpace.ValuesOf` 返回空表并按整数区间处理。
  - `search-space-burst-head.json`：8 个团辅维（4 个 `burst-head-offset-*` × `[0,1,2,3]`、4 个 `weave-slot-*` × `[0,1]`，共 4096 格点）+ 7 个标量生效单值。传给 `--optimizer=cmaes` 时连续维为 0，直接抛 `ArgumentException`。
  - `search-space-burst-head-ranges.json`：仅声明 7 个标量生效单值，刻意省略 8 个团辅维以保持整数区间供 CMA-ES 采样。传给 `--optimizer=discrete` 时未声明维会按基因组默认域枚举导致格点膨胀截断。
- **不同 space 的 `best` 不可直接横向比较**：搜索面（维数、格点数、起点）不同，应与各自 `start score` 比较，或在同一批副本上做逐副本配对 Δ。
- 两份 `burst-head` 文件头部带 `//` 注释，由 `SearchSpace.Parse` 以 `JsonCommentHandling.Skip` 读取。
