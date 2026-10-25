## 背景

CombatRoutine 同时处理每帧调度、ACR DLL 会话、作者界面和 Demo 打包。现在有两套包发布逻辑，目标解析器没有走到最终提交点，部分 UI 声明只停在 DTO 层，timeline/strategy 也有未接线的运行时。测试覆盖了不少独立类，却没有稳定覆盖真正上线使用的 `RotationManager` 和 Demo 成品。

ACR DLL 只从本地目录加载，默认就是可信代码。本设计不尝试拦截恶意 DLL，也不引入签名、白名单、manifest/hash 完整性校验、Trusted renderer、沙箱、capability token 或复杂 ABI 协商。需要解决的是：包的同步回调抛异常时，宿主捕获并记录；包重载或关闭时，旧引用及时释放；每帧主循环照常继续。

## 目标和非目标

**目标：**

- 保留一条简单动作链：ACR intent -> 冻结目标 -> `IMemApiAction`。
- 只保留一个生产包会话/发布实现，清楚处理加载、切换、关闭和 ALC 回收。
- 所有已公开的作者交互要么真正接通，要么删掉，不保留“看起来能用”的空接口。
- 把 ACR 异常限制在对应 resolver、生命周期回调或作者页面内，宿主 update/UI 不被打断。
- Demo、测试、中文文档和实际输出保持一致；热路径不做磁盘 I/O、不临时构建大量集合、不重复扫描注册表。

**非目标：**

- 不做 DLL 安全校验、签名、白名单、权限系统、沙箱或远程包管理。
- 不保留只服务于本地 DLL 信任模型的 manifest、hash、声明式依赖白名单、FullCustom 性能熔断和 strategy/timeline provenance token。
- 不给 ACR 暴露 Dalamud、MemApi、通用 action 提交或第二个 scheduler。
- 不在每帧调度里引入锁、定时器、异步等待、后台线程写状态。
- 不为了“完全兼容”保留无调用方的旧接口和重复实现。

## 设计决定

### 一条动作目标链

`CombatRoutineService` 在最终校验时调用已有目标解析器。Contract 的 `ActionTarget` 先在当前不可变 `CombatFrame` 中解析成对象 ID 或位置，再交给 `IMemApiAction`。找不到、死亡、不可选或分区缺失就返回已有的封闭错误码，不再猜测替代目标。

这样只复用一套目标规则。继续在提交点写 hostile fallback 虽然改动小，但会让治疗、队友和指定对象打到错误目标，不能接受。

### 一个包会话所有者

`RotationManager` 作为唯一的生产加载、发布和关闭入口。重复的 `PackagePublicationManager` 删除。加载约定固定为 `ACR/{文件夹名}/{文件夹名}.dll`：创建 collectible ALC，加载 DLL，找到唯一 `ICombatRoutinePackageEntry`，再读取 definitions。切换/重载时由 scheduler 提供一个明确的“卸载当前 publication”操作，集中清空 resolver 缓存、named flow、活动 plan、待处理 utility 和 attempt。

回调都经过现有 registry。它只保留 session、callback kind、active-count 和 closing 状态，确保 callback 仍在执行时不卸载 ALC。异常在边界捕获并写入有限诊断：resolver 按现有策略禁用；生命周期回调失败记录后结束当前相关流程；FullCustom renderer 失败则切到宿主 fallback。异常不重新抛到 `IFrameworkUpdate` 或 ImGui 绘制循环。

### 一个作者交互分发器

hotkey、Standard Button 和 FullCustom request 都调用同一个 named-flow 分发器。它只检查当前 rotation/session、登记的名称和 scheduler 状态，然后调用已有 `InvokeNamedCommand` 或 `InvokeNamedPlan`。不创建新的 callback registry、队列或权限模型。

Standard UI 补齐 Toggle、Button、Select、Slider、Text。FullCustom 发起 reload 时只写一个轻量标记，由 renderer 返回后的下一帧执行重载，避免回调中重入切换。FullCustom 仍是本地可信包提供的原始 renderer；删除 `Trusted` 标记、超时窗口、栈探针和性能熔断，只保留 callback `try/catch`、context 过期和异常后 fallback。

### timeline/strategy 先收口再扩展

实现时先选一个最小结论：若当前 rotation 没有完整的发布入口和生命周期，就把未接线 runtime 从 production scheduler/snapshot 移出，保留后续独立 change 再做；若保留，则必须绑定当前 session、重载/停止时清理，并返回真实状态。不会再填固定的假 session ID、版本或计数。

### Demo、文档和性能

Demo 拆成清楚的 Standard 和 FullCustom 示例，常量、控件、named flow 和回调分开写，并加简短中文注释说明“这个例子演示什么”。Demo 只输出 DLL 和必要私有依赖；测试从固定目录读取真实 DLL，不再生成、复制或重写 manifest。

最终文档全部用简体中文，表达尽量直接。涉及加载/重载、每帧执行、lease 关闭和作者交互的文档都放 Mermaid 图。代码只为状态转换、异常隔离、资源释放、持久化恢复和 buffer 生命周期补简体中文注释；不机械注释简单赋值。`AGENTS.md` 只记录实际职责、热路径限制和验证命令，避免描述尚未实现的理想架构。

## 风险和取舍

- [重载清理会取消旧 ACR 的未完成工作] -> 这是正确的会话边界；记录取消结果，绝不让旧包继续驱动新会话。
- [回调异常无法修复坏 DLL] -> 宿主只能捕获、记录并禁用本次能力；本地 DLL 本身仍拥有进程权限，这是明确非目标。
- [删除 manifest 后依赖加载变得不明确] -> 保留 collectible ALC 和 Contracts/框架程序集共享规则；私有依赖使用标准 `AssemblyDependencyResolver` 或同目录 probing，普通加载失败由 candidate cleanup 处理。
- [深层 UI/热键覆盖增加测试量] -> 用同一个分发器减少分支，只为公共分发器和 component renderer 建测试。
- [ALC 回收测试在调试器下不稳定] -> 使用弱引用、可配置 GC 次数和宿主计数基线，不把固定次数当功能契约。
- [文档变长] -> 用一张图解释一条主流程，正文只解释关键约束，避免堆砌术语。

## 迁移步骤

1. 先修动作目标和生产会话清理，并把包生命周期测试迁到 `RotationManager`。
2. 删除 manifest、安全/信任和 capability token 相关 surface，同时用标准 ALC 私有依赖解析替换依赖清单。
3. 补齐统一 named-flow 分发器、热键和 Standard/FullCustom 交互。
4. 收口或接入 timeline/strategy，删除假 snapshot。
5. 同步改 Demo 输出、真实 DLL 测试、profile/benchmark 路径和中文文档。
5. 最后运行完整构建、测试、Demo 产物加载和 benchmark smoke test。

## 待确认问题

- timeline/strategy 本轮是完整接入当前 rotation 会话，还是先从 production 链移出；实现开始时根据现有调用方选更小的方案。
- 私有依赖解析选 `AssemblyDependencyResolver` 还是同目录 probing；选择更少自定义代码且能保持 Contracts 类型身份和 ALC 回收的一种。
