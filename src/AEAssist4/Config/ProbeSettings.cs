namespace AEAssist4.Config;

// 真机世界探针（`WorldProbe`）的设置。
//
// 探针把"ACR 这一帧实际看到的世界"按固定节奏写进主日志（每行以 `WORLD ` 开头）。
// 它存在的理由不是"多打点日志"，而是**让离线模拟环境与真机的差异可被测量**：
// 模拟器里的复唱、动画锁、射程、量谱、状态都来自一份手写模型，模型对不对只有真机读数能回答。
//
// **默认开着**：它只写日志、不开端口、不做 I/O 之外的任何事，而且战斗中的输出约每秒 5~6 行
// （主日志本身一小时就滚动一次）。嫌吵就在设置里关；环境变量 `AEASSIST_PROBE=0` 也能整份关掉。
public sealed class ProbeSettings
{
    // 开关。默认 true。
    public bool Enabled { get; set; } = true;

    // `WORLD tick` / `WORLD cd` 的采样间隔（毫秒）。其余行是事件驱动（每次提交/每次动作事件），不受它影响。
    // 调到 250 以下不会更真实，只会更快把日志写满；调到 60 秒以上会漏掉整段 GCD 的细节。
    public int SampleIntervalMs { get; set; } = 1000;

    // 是否在状态变化行里输出完整状态列表（id / 剩余 / 层数 / 来源）。
    // 关掉只省几十个字符，但"某个 buff 到底挂了多久"就再也答不出来——默认开。
    public bool IncludeStatuses { get; set; } = true;
}
