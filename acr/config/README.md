# acr/config 数据文件约定

本目录是门禁与搜索的数据面，改动要跟源码里的默认值一起走。

- **space 文件必须写生效值，改排班默认值时要一起改。** 搜索空间（如 `search-space-burst-head.json`）把没有声明的旋钮钉成单值；这里的值不是"注释用的旧默认"，而是搜索实际会读的取值。排班默认值（`SchedulePlan.Default` / `BardPolicyParameters.Default` / 歌轴提前量等）一改，就要同批把这些单值改到生效值，否则 `search run --space=…` 的 `start score` 会与 `eval` 的 aggregate 对不上，普查结果也不再是"在现行排班周围"。
  - 例：`song-cut-lead-third-ms` 自 P2b 起生效值是 `9500`（军神段提前 9.5 秒），文件里必须写 `9500`；写 `11000` 会让搜索从一个生产已经不用的点起跑。

## 两份 burst-head space：谁给谁用，为什么不能合并

| 文件 | 给哪个优化器 | 声明了什么 |
|---|---|---|
| `search-space-burst-head.json` | `search run --optimizer=discrete`（离散穷举 / 坐标下降） | 8 个团辅维给**显式取值表**（4 个 `burst-head-offset-*` × `[0,1,2,3]`、4 个 `weave-slot-*` × `[0,1]`，共 `4⁴ × 2⁴ = 4096` 格点）+ 7 个标量各钉一个生效单值 |
| `search-space-burst-head-ranges.json` | `search run --optimizer=cmaes`（连续维搜索） | 只声明那 7 个标量并钉生效单值；8 个团辅维**故意不声明** |

**为什么要两份而不是一份**：`Search/SearchSpace.cs` 的声明语法只有「给 `values` 列表」这一种，**没有区间语法**——想让某一维保持区间，唯一的办法是**不在文件里声明**它（`StrategyGenomeSpace.ValuesOf` 对未声明维返回空表 ⇒ 整数区间维）。所以：

- 一份文件里同时写 `weave-slot-*` 的 `[0,1]` 和「让它们保持区间」是互斥的；合并后 `cmaes` 会把 8 个团辅维全部判成离散 / 钉死维（`StrategyGenomeSpace.DiscreteKnobs` / `PinnedKnobs`），连续维为 0，`search run --optimizer=cmaes` 直接 `ArgumentException`。
- 反过来，用 `-ranges.json` 跑 `--optimizer=discrete` 也不行：没有取值表的维度会按基因组默认域枚举（实际会从 256 点膨胀到 `8 192 000` 点再截断）。

**不同 space 的两跑不能直接比较 `best`**：搜索面（维数、格点数、起跑点）都不一样，`best` 是在各自的面里取的最大值——只能各自与自己那次 `start score` 比，或换算成同一批副本上的逐副本配对 Δ 再比。

两份文件的头部都用 `//` 注释重申这条（`SearchSpace.Parse` 用 `JsonCommentHandling.Skip` 读它们，注释合法；这两个文件也只有它在读）。

- 门禁数据（`thresholds-*.json`、`fidelity-thresholds.json`、`kpi-deviation-ledger.json`、`fflogs-top20.json`）的判据口径见 `acr/docs/combat-routine-release-baseline.md`。
