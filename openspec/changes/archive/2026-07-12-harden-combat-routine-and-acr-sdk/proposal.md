## 为什么要做

CombatRoutine 现在的问题主要是功能链路不完整、职责重复和代码难读：动作目标没有按声明解析，热键和部分作者界面控件没有真正接到运行时，重载后可能残留旧 ACR 对象。现有代码还保留了 manifest/hash、依赖白名单、Trusted renderer、capability token 等本地 DLL 场景不需要的安全模型，并把很多关键状态转换压成短代码，导致 review 必须靠猜。

## 会改什么

- 所有 ACR 动作统一走已有的目标解析器，按当前帧冻结真实目标后再提交，不再把不同目标一律当成敌对目标。
- 合并重复的包发布/重载职责，明确 ACR 加载、切换、回调、卸载和 scheduler 清理顺序，避免旧会话残留。
- 补齐已声明的 Standard 控件、热键、NamedPlan、NamedCommand 和 FullCustom reload 的实际分发路径。
- ACR 回调异常统一隔离、记录有限诊断并按场景停止当前 ACR 能力，不能让异常冒出到宿主 update/UI 主循环。
- 删除本地 ACR 不需要的 manifest、SHA-256、依赖白名单、FullCustom 信任标记/性能熔断、strategy/timeline capability token 等安全设计；加载约定收敛为固定目录和 DLL 名称。
- 保留 collectible ALC、callback active-count、关闭延迟释放、容量/数值/注册唯一性校验，因为它们保证重载、内存有界和宿主不崩溃，不是安全沙箱。
- 精简未接线的 timeline/strategy 表面：要么接入当前会话并返回真实状态，要么从生产链移出，不能继续返回假数据。
- 重写 Demo 为清楚、可运行的 Standard 和 FullCustom 示例；让测试直接验证真实打包产物。
- 补齐简体中文、口语化的作者文档和 `AGENTS.md`；复杂流程用 Mermaid 架构图说明。
- 将调度、包会话、ALC 释放、作者持久化和热路径代码从压缩表达式改为清晰阶段；只为状态机、异常隔离、资源释放和 buffer 生命周期补简体中文注释。
- 修复验收 profile、benchmark 路径和测试缺口，并把每帧热路径的分配、I/O 和重复查找作为验收项。

## 能力范围

### 新能力
- `combat-routine-package-demo`: 可直接参考的 ACR Demo、固定目录加载约定、中文作者说明和真实 DLL 产物测试。

### 修改已有能力
- `combat-routine-targeting`: 动作提交必须使用统一的冻结目标解析结果。
- `combat-routine-rotation-loading`: 用固定目录/DLL 约定简化加载，统一生产重载生命周期，并隔离包回调错误。
- `combat-routine-acr-ui-host`: 完整分发 FullCustom 和 Standard 的封闭请求，但不增加包安全授权机制。
- `combat-routine-hotkeys`: 让已声明热键进入真实 update 分发。
- `combat-routine-acr-authoring-context`: 让 NamedCommand/NamedPlan 请求有实际、可诊断的结果。
- `combat-routine-trigger-timeline`: 明确 timeline/strategy 是否接入生产会话，禁止假 snapshot。

## 影响范围

- Core：`Modules/CombatRoutine` 下的 Scheduling、Targeting、Rotation、Authoring、Hotkeys、Timeline、Strategy 和模块 UI。
- Demo：`AEAssist.ACR.Demo` 的代码、固定 DLL 输出目录和说明。
- 验证：CombatRoutine 测试、benchmark 工程、profile 路径、真实 ACR 产物的加载与卸载测试。
- 文档：CombatRoutine、Contracts、Demo、benchmark 相关 `AGENTS.md`，以及新增的简体中文 ACR 作者指南。
