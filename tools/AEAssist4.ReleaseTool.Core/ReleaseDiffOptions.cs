namespace AEAssist4.ReleaseTool.Core;

// 差异选项：是否保留旧文件，以及本次选中的 ACR 包（只有选中的包才允许删旧文件）。
public sealed class ReleaseDiffOptions
{
    public bool KeepStale { get; init; }

    public IReadOnlyCollection<string>? SelectedAcrPackages { get; init; }
}
