namespace AEAssist4.Framework.OnlineData;

// 后台线程一次发布载荷与同步状态，面板每帧读取同一份快照。
internal sealed record OnlineResourceSnapshot<T>(T? Data = null, DateTimeOffset? DownloadedAtUtc = null,
    DateTimeOffset? CheckedAtUtc = null, bool IsRefreshing = false, string? Failure = null) where T : class;
