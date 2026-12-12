namespace AEAssist4.ReleaseTool.Services;

// 发布进度快照：Fraction < 0 表示该阶段不支持精确进度，界面用不确定进度条。
public sealed record ReleaseProgress(string Stage, string Message, double Fraction = -1);
