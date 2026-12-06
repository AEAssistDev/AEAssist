# 架构图维护

本文规定 `docs/diagrams/` 与 `acr/docs/diagrams/` 的维护方式；行为契约在 `openspec/specs/`。

## 图源与产物

每张架构图同时入库：

- 图源：`*.mmd`（唯一出处）；
- 产物：`*.svg`（由图源渲染，供无 Node 环境直接查看）。

更新流程：修改 `.mmd` 后重新渲染 `.svg`：

```powershell
npx -y @mermaid-js/mermaid-cli -i docs/diagrams/<name>.mmd -o docs/diagrams/<name>.svg
```

## 三张必备图

1. `docs/diagrams/framework-architecture.mmd` — 宿主接入路径、DI 组合根、游戏数据访问层与各工程依赖关系；
2. `docs/diagrams/combat-routine-frame.mmd` — CombatRoutine 单帧各阶段执行顺序及旁路（窗口关闭、暂停、无当前 ACR）；
3. `acr/docs/diagrams/acr-architecture.mmd` — ACR 包 ABI 边界、加载与重载协议、作者可见面与宿主内部面分界。

## 唯一出处与权威

- 同一主题的图只在一处完整维护，其他文档直接链接图源或 SVG，不复制等价文字描述。
- 架构图与 `openspec/specs/` 冲突时，以规格为准并修正图。
