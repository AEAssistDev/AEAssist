using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace AEAssist4.Loader.Updater;

// 更新状态：记录上次发布版本、受管文件、哈希缓存与未完成的应用日志。
// 放在插件配置目录，跨游戏重启保留；损坏时改名留存并从空状态开始（宁可少删，不可误删）。
internal sealed class UpdateState
{
    public int SchemaVersion { get; set; } = 1;

    public string? ReleaseVersion { get; set; }

    public string? ReleaseId { get; set; }

    public string? ManifestETag { get; set; }

    public string? RuntimeRoot { get; set; }

    public List<string> ManagedFiles { get; set; } = [];

    // 用户勾选的可选内容包；null = 尚未迁移，Loader 会按「本地已存在该包或清单默认勾选」初始化一次。
    public List<string>? EnabledOptionalModules { get; set; }

    public Dictionary<string, LocalFileStamp> LocalFiles { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public PendingApply? PendingApply { get; set; }

    public DateTimeOffset? LastUpdatedUtc { get; set; }
}

internal sealed class LocalFileStamp
{
    public long Size { get; set; }

    public long MtimeUtcTicks { get; set; }

    public string Sha256 { get; set; } = string.Empty;
}

internal sealed class PendingApply
{
    public string BackupDirectory { get; set; } = string.Empty;

    public bool HasPreviousSnapshot { get; set; }

    public string? PreviousReleaseVersion { get; set; }

    public string? PreviousReleaseId { get; set; }

    public List<string> PreviousManagedFiles { get; set; } = [];

    public Dictionary<string, LocalFileStamp> PreviousLocalFiles { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public List<PendingApplyEntry> Entries { get; set; } = [];
}

internal sealed class PendingApplyEntry
{
    public string Path { get; set; } = string.Empty;

    public bool Existed { get; set; }

    public string? BackupPath { get; set; }

    // 应用时的绝对落点；旧状态文件没有该字段（null）时回退到按当前布局重新映射。
    public string? TargetPath { get; set; }
}

internal sealed class UpdateStateStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    private readonly string _statePath;

    public UpdateStateStore(string configDirectory)
    {
        ConfigDirectory = configDirectory;
        _statePath = Path.Combine(configDirectory, "runtime-state.json");
    }

    public string ConfigDirectory { get; }

    public string StatePath => _statePath;

    public UpdateState Load()
    {
        if (!File.Exists(_statePath))
            return new UpdateState();

        try
        {
            var bytes = File.ReadAllBytes(_statePath);
            var state = JsonSerializer.Deserialize<UpdateState>(bytes, JsonOptions) ?? new UpdateState();
            return Normalize(state);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            TryQuarantine();
            return new UpdateState();
        }
    }

    public void Save(UpdateState state)
    {
        Directory.CreateDirectory(ConfigDirectory);

        var bytes = JsonSerializer.SerializeToUtf8Bytes(state, JsonOptions);
        var tempPath = _statePath + ".tmp";
        File.WriteAllBytes(tempPath, bytes);
        File.Move(tempPath, _statePath, overwrite: true);
    }

    public void SavePendingApply(PendingApply? pendingApply, UpdateState state)
    {
        state.PendingApply = pendingApply;
        Save(state);
    }

    private static UpdateState Normalize(UpdateState state)
    {
        state.ManagedFiles ??= [];
        state.LocalFiles ??= new Dictionary<string, LocalFileStamp>(StringComparer.OrdinalIgnoreCase);

        if (!ReferenceEquals(state.LocalFiles.Comparer, StringComparer.OrdinalIgnoreCase))
        {
            var copy = new Dictionary<string, LocalFileStamp>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in state.LocalFiles)
                copy[pair.Key] = pair.Value;
            state.LocalFiles = copy;
        }

        state.PendingApply?.Entries.RemoveAll(entry => string.IsNullOrWhiteSpace(entry.Path));
        if (state.PendingApply is not null)
        {
            state.PendingApply.PreviousManagedFiles ??= [];
            state.PendingApply.PreviousLocalFiles ??= new Dictionary<string, LocalFileStamp>(StringComparer.OrdinalIgnoreCase);
        }

        return state;
    }

    private void TryQuarantine()
    {
        try
        {
            var quarantine = _statePath + ".corrupt-" + UpdateClock.UtcDateTime.ToString("yyyyMMddHHmmss");
            File.Move(_statePath, quarantine, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 无法改名时保持原文件，下次仍会走损坏回退；不向调用方抛异常。
        }
    }
}
