namespace AEAssist4.Framework.Diagnostics;

// 读/写日志最低级别。
//
// 单独抽一个接口是为了让**路由器能在单元测试里裸跑**：它只关心"调到没调到"与"旧级别是谁"，
// 不需要一个真的 Serilog。生产实现见 `DebugLogLevelController`。
internal interface IDebugLogLevelController
{
    // 当前最低级别名。
    string Current { get; }

    // 设置最低级别，返回**旧**级别；认不出的级别返回 null 且**不改**。
    //
    // 这个"返回旧值"的形状是为了让调用方能在响应里给出前后对照，而不必自己先读一次再写一次
    // ——那两次之间会有另一个请求插进来的缝。
    string? Set(string level);
}
