namespace AEAssist4.Config;

// 标点侧信道队友发现设置：默认开启自动应答与查询后自动还原，仅保留进本开圈自动查询开关。
public sealed class WaymarkPeerDiscoverySettings
{
    // 是否在进入副本且起始限制圈解除时自动发起一次队友查询（每次副本仅触发一次）。
    public bool AutoQueryOnDutyStart { get; set; } = true;
}
