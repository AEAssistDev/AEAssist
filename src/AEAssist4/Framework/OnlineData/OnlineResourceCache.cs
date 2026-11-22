namespace AEAssist4.Framework.OnlineData;

// 将最后一份有效载荷与对应的 HTTP 校验标识一起保存。
internal sealed record OnlineResourceCache<T>(T? Data, string? ETag, DateTimeOffset? DownloadedAtUtc = null) where T : class;
