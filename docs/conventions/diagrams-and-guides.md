# 架构图维护

本文规定 `docs/diagrams/` 的维护方式，不描述系统行为。

## 图源与产物分别入库

每张图同时入库：

- 图源：`docs/diagrams/*.mmd`，是这张图的唯一出处；
- 产物：`docs/diagrams/*.svg`，由图源渲染，供无 Node 环境直接查看。

改图流程：改 `.mmd`，重新渲染 `.svg`。

```powershell
npx -y @mermaid-js/mermaid-cli -i docs/diagrams/<name>.mmd -o docs/diagrams/<name>.svg
```

## 三张必备图

宿主 `docs/diagrams/` 两张，ACR 那张在 `acr/docs/diagrams/`：

1. **整体框架架构图**（`framework-architecture.mmd`）— 宿主接入的三条路径、DI 组合根、游戏数据访问层与各工程之间的关系；
2. **CombatRoutine 单帧逻辑时序图**（`combat-routine-frame.mmd`）— 一帧内各阶段的真实顺序，含窗口关闭、暂停、无当前 ACR 等旁路；
3. **ACR 架构图**（`acr/docs/diagrams/acr-architecture.mmd`）— ACR 包的 ABI 边界、加载与重载协议、作者可见面与宿主内部面的分界。

这三者分别回答“系统由什么组成”、“一帧里发生了什么”、“插件作者能碰到什么”。

## 同一张图只在一处详述

同一主题的图只在一处完整出现；其他文档不复制该图或等价的文字描述，改为指向图源或 SVG。

## 图描述的行为以规格为准

图与 `openspec/specs/` 的行为契约一致。二者冲突时以规格为准并修正图。
