namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 切点所属（或之后最近的）一个爆发窗口：起止毫秒与是否存在。
/// <see cref="Found"/> = false（之后再无窗口）时起止都取 parse 时长。
/// </summary>
public readonly record struct LearnedLabelWindow(long StartMs, long EndMs, bool Found);
