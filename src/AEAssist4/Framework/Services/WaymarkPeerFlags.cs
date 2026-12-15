namespace AEAssist4.Framework.Services;

/// <summary>
/// 标点侧信道握手协议的状态标志位（编码在 4 bit 载荷中）。
/// </summary>
[Flags]
public enum WaymarkPeerFlags : byte
{
    None = 0,

    /// <summary>支持查询结束后自动还原标点。</summary>
    SupportsRestore = 1 << 2,

    /// <summary>本次发送方为查询发起者（用于触发队友应答并防止应答死循环）。</summary>
    IsInitiator = 1 << 3,
}
