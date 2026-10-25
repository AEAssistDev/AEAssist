namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一个**三 buff 交叠窗**的 KPI 明细（契约的 <c>windows[]</c> 行）。窗口由「猛者、战斗之声、光明神
/// 同时有剩余」的极大连续采样帧段定义：<see cref="StartMs"/> = 首帧时刻，
/// <see cref="EndMs"/> = 末帧时刻 + 末帧的 <c>dt</c>（最后一帧的 dt = 0）。
/// 动作计数不分 lane（oGCD 也数），GCD 计数只数 <c>IsGcd</c>。
/// </summary>
/// <param name="Kind">窗口种类；v1 只有 <c>burst-overlap</c>。</param>
/// <param name="StartMs">窗起点（毫秒，首帧 <c>AtMs</c>）。</param>
/// <param name="EndMs">窗终点（毫秒，末帧 <c>AtMs + dt</c>，采样分辨率 100ms）。</param>
/// <param name="Opening">开场窗：<c>StartMs &lt;= 60_000</c>，绝峰箭 / 爆破箭期望各减 1。</param>
/// <param name="Rushed">收尾窗：<c>DurationMs - StartMs &lt;= 20_000</c>，纷乱箭 / 伶牙俐齿 / 九天 / 侧风 / 共鸣 / 返场六项期望各减 1。</param>
/// <param name="Gcds">窗内成功提交的 GCD 数（trace 的 <c>IsGcd</c> 且时刻落在 [Start, End)）。</param>
/// <param name="ExpectedGcds">契约期望的窗内 GCD 数（v1 恒 7；8 GCD 变体未测）。</param>
/// <param name="Shortfall">逐动作短缺合计 = Σ max(0, 期望 − 实际)。</param>
/// <param name="Actions">逐动作实际计数（9 个被跟踪动作键；碎心箭与死亡箭雨合并一行）。</param>
/// <param name="ExpectedActions">逐动作期望计数（已应用开场 / 收尾豁免，下限 0；9 项：爆破箭 / 伶牙俐齿 / 绝峰箭 / 共鸣箭 / 返场余音 / 九天连箭 / 侧风诱导箭 / 纷乱箭 / 碎心箭+死亡箭雨 3）。</param>
public readonly record struct BardKpiWindow(
    string Kind,
    long StartMs,
    long EndMs,
    bool Opening,
    bool Rushed,
    int Gcds,
    int ExpectedGcds,
    int Shortfall,
    IReadOnlyDictionary<string, int> Actions,
    IReadOnlyDictionary<string, int> ExpectedActions);
