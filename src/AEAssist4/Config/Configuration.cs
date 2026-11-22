using Dalamud.Configuration;
using Dalamud.Plugin;

namespace AEAssist4.Config;

// 插件配置（持久化经 IPluginConfiguration）。放顶层 Config/ 便于人查看/修改。
// 注意：命名空间用 AEAssist4.Config（非 ...Configuration），类型 Configuration 与命名空间段不再同名，
// 规避了原先在 Framework.Configuration 时的 CS0118 解析冲突。
// 插件根配置：版本与授权 key，经 IPluginConfiguration 持久化。
[Serializable]
public class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 0;

    public string AuthKey { get; set; } = string.Empty;

    public CombatRoutineSettings CombatRoutine { get; set; } = new();

    public TargetSelectorSettings TargetSelector { get; set; } = new();

    // 在线数据中心的本地群攻采集开关。
    public bool RecordEnemyAoes { get; set; }

    // 调试 RPC（回环 HTTP 取数端点）。**插件级**而不是 ACR 级的设置：它服务的是宿主自身
    // 的可观测性，与具体 ACR 无关。默认关着，见 DebugRpcSettings 的类头。
    public DebugRpcSettings DebugRpc { get; set; } = new();

    // 真机世界探针：把 ACR 每帧实际看到的世界写进日志，用来对照/修正离线模拟环境。
    // 与 DebugRpc 同级、同在插件级：它记录的是宿主看到的世界，不属于任何一个 ACR。
    public ProbeSettings Probe { get; set; } = new();

    public void Save(IDalamudPluginInterface pluginInterface)
    {
        pluginInterface.SavePluginConfig(this);
    }
}
