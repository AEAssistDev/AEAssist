namespace AEAssist4.Framework.Diagnostics;

// 调试 RPC 服务对外的状态。`/where` 与设置界面读的是同一份（唯一真相来源在 `DebugRpcState`）。
public readonly record struct DebugRpcStatus(
    // 配置里开着。
    bool Enabled,
    // 已经真的监听到端口。
    bool Bound,
    // 监听地址；没绑上时为 null。
    string? Url,
    // 没绑上的原因（端口被占、权限不足等）；绑上了时为 null。
    string? FailureReason);
