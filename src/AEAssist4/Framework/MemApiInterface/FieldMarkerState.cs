namespace AEAssist4.Framework.MemApi;

/// <summary>
/// 单个场地标点的状态快照（使用原生毫米整数坐标，1000 = 1.000 米）。
/// </summary>
public readonly record struct FieldMarkerState(bool Active, int XMm, int YMm, int ZMm);
