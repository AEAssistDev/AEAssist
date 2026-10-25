## 背景

本 change 组合既有 frame、execution、session、strategy/timeline 与 authoring 能力，不重新定义它们。

## 决策

### UI 模式

`Standard` 只使用 G5 的共享 closed component schema 和宿主值。`FullCustom` 仅向显式 trusted package 提供一个 raw renderer；宿主先绘制安全导航并在 renderer 故障后回退。该 ABI 不构成进程或 ImGui 安全边界。

### Renderer 遏制

异常立即禁用 renderer。耗时使用可配置滚动窗口预算，综合近期调用的超时次数与持续时间决定是否从下一帧禁用；不规定单次 2 ms、128 次预热或 4096 次测量。stack probe 可用于定位 ImGui 状态问题，但关闭 probe 不影响正确性和 release gate。

### Diagnostics

聚合服务每次读取各 provider 的 immutable snapshot，返回按 section 分组的宿主值。provider 故障只标记对应 section unavailable。聚合层不重排事件、不续接 sequence，也不创建全局 correlation envelope。

### Acceptance

只维护跨层 E2E：无 timeline 基线、timeline 叠加、两种 UI 模式、交互、renderer 故障、reload、过期上下文和 ALC 回收。release gate 直接对全部 active changes 执行 strict validate，再执行 Release build 和测试项目，不消费自定义 evidence JSON。时间预算 profile 使用整数毫秒字段；ALC 循环次数来自 `benchmark-profile.json`。

## 风险

- FullCustom 可阻塞或破坏共享进程；仅对 trusted package 开放。
- 滚动预算可能受机器影响；阈值留在 profile 中并由注入时钟测试。
