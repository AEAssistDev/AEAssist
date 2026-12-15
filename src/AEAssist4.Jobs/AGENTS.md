# AEAssist4.Jobs — 宿主内置职业事实

纯 net10.0 库，仅依赖战斗契约与编译期分析器，不依赖 Core、Dalamud、模拟器或 ACR。见 `docs/contracts/jobs.md` 与 `docs/simulation-add-a-job.md`。

- 每个职业一个目录，包含动作表、事实、量谱、真机读取及探针；`IJobDefinition` 组合 `IJobWorld` 和 `IJobClient`。部分职业同命名空间下暴露公共动作目录（如 `AEAssist4.Jobs.Machinist.MachinistActions`）。不要在此实现优先级或决策。
- 新职业在 `JobCatalog` 的清单中声明一次。`For` / `ForGauge` 共享同一实例，未知键返回 null；不提供运行时写入口。
- `Simulation/` 存放共享动作、状态、量谱模型和模拟钩子。世界的可变状态仅属于各自的 `JobGaugeModel`。
- `Client/` 存放真机量谱与诊断接口。`JobProbeLines` 只提供通用格式，职业字段归各自探针，每个探针独立创建 tracker；`IJobClient.RaiseActionId` 声明职业复活规范动作 ID（无复活为 null）。
- `JobActionPositional` 提供六近战职业技能 ID 到身位要求常量（`None`/`Rear`/`Flank`/`Front`）的纯静态映射。
- `JobFactsHasher` 统一生成事实指纹，`AcrCapabilityExporter` 向时间轴导出职业量谱字段。
- 修改共享模型后验证宿主与 ACR；`JobCatalogTests` 校验全职业索引和世界隔离。
