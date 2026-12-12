namespace AEAssist4.Config;

// 真机世界探针（WorldProbe）设置：按固定节奏输出每帧世界状态到主日志（以 WORLD 开头），用于对照离线模拟环境。
// 默认关闭：这类逐帧读数只用于排障，常开会把日志写满；需要时在设置界面开启，或用环境变量 AEASSIST_PROBE=1 打开。
public sealed class ProbeSettings
{
    // 开关。默认 false。
    public bool Enabled { get; set; }

    // `WORLD tick` / `WORLD cd` 的采样间隔（毫秒）。其余行是事件驱动（每次提交/每次动作事件），不受它影响。
    // 调到 250 以下不会更真实，只会更快把日志写满；调到 60 秒以上会漏掉整段 GCD 的细节。
    public int SampleIntervalMs { get; set; } = 1000;

    // 是否在状态变化行里输出完整状态列表（id / 剩余 / 层数 / 来源）。
    // 关掉只省几十个字符，但"某个 buff 到底挂了多久"就再也答不出来——默认开。
    public bool IncludeStatuses { get; set; } = true;
}
