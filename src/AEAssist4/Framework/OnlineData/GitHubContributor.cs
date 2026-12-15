using System.Collections.Immutable;

namespace AEAssist4.Framework.OnlineData;

// GitHub 贡献者单条只读信息（头像路径仅在原子落盘完成后填充）。
internal sealed record GitHubContributor(
    long Id,
    string Login,
    int Contributions,
    string AvatarUrl,
    string HtmlUrl,
    string? AvatarFilePath = null);

// GitHub 贡献者列表的不可变UI快照。
internal sealed record GitHubContributorsSnapshot(
    ImmutableArray<GitHubContributor> Contributors,
    bool IsLoading,
    DateTimeOffset? UpdatedAtUtc,
    string? Failure)
{
    /// <summary>空初始快照。</summary>
    public static readonly GitHubContributorsSnapshot Empty = new([], false, null, null);
}
