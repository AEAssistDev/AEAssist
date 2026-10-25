## 原因

CombatRoutine 需要最终的宿主 UI 页面，并通过跨层端到端测试确认生产栈可发布。

## 变更内容

- 保留 `Standard` 与 trusted `FullCustom` 边界。
- `Standard` 使用 G5 共享的 closed host UI component schema。
- `FullCustom` 是显式受信任 raw ImGui ABI；stack probe 仅为可选诊断，不是正确性或发布条件。
- renderer 使用滚动窗口超时预算，避免单次调用阈值和固定样本数契约。
- diagnostics 仅组合各 provider 当前 snapshot，不建立全局 sequence 或 correlation ledger。
- acceptance 只保留跨层 E2E，release gate 直接运行当前 build/tests。
- ALC 循环次数由 profile 配置，不写死在契约中。

## 能力

### 新增能力
- `combat-routine-acr-ui-host`

### 修改能力
- `combat-routine-rotation-loading`
- `combat-routine-authoring-diagnostics`
- `combat-routine-runtime-control`
