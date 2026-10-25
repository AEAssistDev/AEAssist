## 1. UI Host

- [x] 1.1 实现 `Standard` 页面并复用 G5 shared UI component schema。
- [x] 1.2 实现 trusted `FullCustom` renderer、宿主安全导航、异常回退和 lease 生命周期。
- [x] 1.3 将 stack probe 实现为可关闭的诊断功能，不作为 gate 条件。

## 2. Renderer 与 diagnostics

- [x] 2.1 实现 profile 驱动的滚动窗口 renderer 超时预算和注入时钟测试。
- [x] 2.2 组合各 provider snapshot；单 provider 故障不影响其他 section 或 execution。
- [x] 2.3 暴露页面模式、renderer health 和 fallback runtime snapshot。

## 3. 跨层验收

- [x] 3.1 添加无 timeline、timeline 叠加、Standard、FullCustom、交互和故障 E2E。
- [x] 3.2 添加 reload、过期 context、rotation/timeline 独立卸载和 ALC 回收 E2E；循环次数读取 profile。
- [x] 3.3 更新 Demo/Simulator fixture，使其复用生产 page host。

## 4. Release Gate

- [x] 4.1 简化 `release.ps1`，直接运行全部 active changes 的 strict validate、Release build 和当前测试项目。
- [x] 4.2 运行 release gate 并修复全部失败，不生成或校验自定义 evidence chain。
