namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>
/// 已编译时间轴 C# 脚本的元信息：源码相对路径列表、内容指纹哈希与导出的 <see cref="ITimelineJobScript"/> 实现类名。
/// </summary>
public sealed record TimelineScriptMetadata(
    string SourceHash,
    IReadOnlyList<string> SourcePaths,
    IReadOnlyList<string> ScriptClassNames);
