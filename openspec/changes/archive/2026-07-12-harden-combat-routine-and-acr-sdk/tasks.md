## 1. 先收口核心执行链

- [x] 1.1 确认 timeline/strategy 的最小处理方案：接入当前会话，或从生产 scheduler/snapshot 移出。
- [x] 1.2 删除 manifest、SHA-256、声明式 dependency 白名单和对应 Contracts/测试/Demo 打包代码；加载入口收敛为 `{文件夹}/{文件夹}.dll`。
- [x] 1.3 将 ALC 的私有依赖解析改为标准 `AssemblyDependencyResolver` 或同目录 probing；保留 Contracts、BCL 与 Default 上下文的类型身份共享和 collectible unload。
- [x] 1.4 删除 FullCustom `Trusted`、renderer profile、超时窗口、栈探针和性能熔断；保留 callback catch、异常后 fallback 与 context 过期。
- [x] 1.5 删除 strategy/timeline 的 `HostProvenanceToken`、capability/phase 校验及对应 rejection surface；保留 payload、容量、数值和版本正确性校验。
- [x] 1.6 将 callback registry 简化为 session、callback kind、active-count 和 closing gate；保留 callback 执行期间延迟释放 ALC 的行为。
- [x] 1.7 在 `CombatRoutineService` 中让所有 `ActionTarget` 走统一目标解析器，提交给 `IMemApiAction` 的只能是冻结后的对象或位置。
- [x] 1.8 覆盖 Self、敌对、队友、友方、PartySlot、ObjectId、Location、目标过期和分区不可用的服务级测试。
- [x] 1.9 删除重复的 `PackagePublicationManager`，让 `RotationManager` 成为唯一生产会话入口。
- [x] 1.10 增加 scheduler 的 publication 安装/卸载操作，集中清理旧 resolver、named flow、plan、utility、attempt 和回调引用。
- [x] 1.11 统一处理 resolver、生命周期和 FullCustom 回调异常：记录有限诊断、禁用或结束当前 ACR 能力，异常不得冒出宿主主循环。
- [x] 1.12 增加真实 `RotationManager` 的成功重载、失败保留旧包、切换、生命周期顺序和 ALC 回收测试。

## 2. 补齐作者交互

- [x] 2.1 实现 `CombatRoutineHotkeys` update 阶段，采集一次输入状态并分发当前 rotation 的热键。
- [x] 2.2 实现一个共享 named-flow 分发器，供 hotkey、Standard Button 和 FullCustom request 调用。
- [x] 2.3 完成 Standard 的 Toggle、Button、Select、Slider、Text 渲染、校验和持久化反馈，删除无用绘制代码。
- [x] 2.4 让 FullCustom 的 NamedCommand、NamedPlan、reload 和 diagnostics request 有真实结果；reload 在 renderer 返回后的下一帧执行。
- [x] 2.5 覆盖输入焦点、按键边缘、重载后仍按住、全部控件、错误 renderer、过期 context 和 named flow 拒绝路径的端到端测试。

## 3. 收口状态、持久化和性能

- [x] 3.1 按第 1.1 项的结论接入或移除 timeline/strategy；snapshot 只能返回真实值或明确 unavailable。
- [x] 3.2 修复 timeline 重新发布后复用旧 trigger state 的问题，并添加 repeat/cooldown 回归测试。
- [x] 3.3 让 authoring/timeline 持久化失败可见，定义关闭时 drain 行为，移除 update/UI 热路径的同步文件 I/O。
- [x] 3.4 为拒绝写入、快速连续更新、关闭竞争和恢复写入添加测试。
- [x] 3.5 检查每帧执行、热键和 renderer 路径：避免 LINQ/临时集合、重复查表和磁盘 I/O；用现有 benchmark 或分配测试验证改动没有回退。

## 4. 整理 Demo 和中文文档

- [x] 4.1 删除 Demo manifest/hash 生成；将 Demo 输出收敛为固定目录内的 DLL 和必要私有依赖。
- [x] 4.2 直接验证真实 Demo DLL、目录命名、私有依赖解析和加载结果；测试不得临时重写 package 元数据。
- [x] 4.3 将 Demo 拆成清楚的 Standard/FullCustom fixture，提取常量，补充简短中文注释，删除未使用代码。
- [x] 4.4 新增简体中文、口语化的 ACR 作者指南，说明项目结构、固定 DLL 加载约定、生命周期、作者 UI、重载、错误表现和性能限制。
- [x] 4.5 在作者指南中为“加载与重载”“每帧执行”“作者交互”补 Mermaid 架构图。
- [x] 4.6 更新 CombatRoutine、Contracts、Demo、benchmark 和相关子目录的 `AGENTS.md`；内容必须为简体中文，并只描述现有职责、热路径限制和验证命令。
- [x] 4.7 格式化并重构 `CombatScheduler`、`RotationManager`、`PackageInvocationRegistry`、`CombatFramePublisher`、`RotationAuthoringFacade`、`AtomicJsonStore`、`TimelineRuntime`、`StrategyControlRuntime`、`CombatRoutineService` 和关键测试：拆开状态转换/副作用/返回值混杂的单行代码。
- [x] 4.8 为包会话关闭、callback 异常隔离、每帧 scheduler 阶段、attempt/plan 状态、持久化恢复、双缓冲 frame 生命周期补充简体中文注释；不为简单 getter、赋值或显而易见分支添加机械注释。
- [x] 4.9 为公开 Contracts 补充必要简体中文 XML 注释，至少覆盖 callback 有效期、Submitted/Confirmed、resolver stop、plan、FullCustom context 和已实现 hotkey/component 语义；删除已废弃安全模型的说明。

## 5. 修复验收并验证

- [x] 5.1 将 `benchmark-profile.json` 移到稳定的非 archive 路径，修复当前失败的 profile 测试。
- [x] 5.2 将 acceptance 改为 profile 驱动的真实 Demo 加载、渲染、重载、关闭和弱引用回收循环。
- [x] 5.3 让 benchmark 输出路径可配置且自动创建；将 benchmark 加入 solution 或在中文文档中给出明确独立命令。
- [x] 5.4 运行 focused tests、真实 Demo 产物测试、benchmark smoke test、`dotnet build AEAssist4.sln` 和完整 CombatRoutine tests，并记录无法在当前环境完成的项。
