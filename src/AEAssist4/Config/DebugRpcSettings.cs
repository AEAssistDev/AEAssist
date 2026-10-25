namespace AEAssist4.Config;

// 调试 RPC 的设置。
//
// **默认关着**：它是纯调试用的东西，一般人不会用；而开着等于在回环上多一个能读到战斗内部状态的
// 端点（有令牌，但那仍是一个额外的面）。所以默认值是"关"，而不是"开着但没人知道"。
public sealed class DebugRpcSettings
{
    // 开关。默认 false。
    public bool Enabled { get; set; }

    // 监听端口。默认 27183。
    //
    // **不做端口扫描**：扫出"哪个端口是哪个实例"的歧义比"绑不上"更难查——绑不上有明确的原因，
    // 而扫到别人的端口会给出一个看起来成功的错误答案。测试用 0 拿临时端口。
    public int Port { get; set; } = 27183;
}
