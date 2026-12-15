namespace AEAssist4.Framework.Services;

/// <summary>
/// 从场地标点坐标中解码出的单条侧信道报文。
/// </summary>
public readonly record struct WaymarkPeerPacket(int SlotIndex, WaymarkPeerFlags Flags, byte Nonce);
