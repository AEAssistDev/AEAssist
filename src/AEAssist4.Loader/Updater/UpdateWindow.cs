using System;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace AEAssist4.Loader.Updater;

// 启动窗口：先显示版本列表，用户确认后才下载并加载 Core；不会自动加载最新版。
internal sealed class UpdateWindow
{
    private readonly RuntimeUpdateService _service;
    private readonly LoaderLocalization _loc;

    public UpdateWindow(RuntimeUpdateService service)
    {
        _service = service;
        _loc = service.Localization;
    }

    public void Draw()
    {
        var snapshot = _service.Snapshot;
        if (!snapshot.IsActive)
            return;

        // 检查阶段很快完成时不闪窗；版本选择/失败必须常驻。
        if (snapshot.Stage == UpdateStage.Checking
            && UpdateClock.UtcDateTime - snapshot.StartedUtc < TimeSpan.FromMilliseconds(700))
        {
            return;
        }

        ImGui.SetNextWindowSize(new Vector2(680, 560), ImGuiCond.FirstUseEver);
        var display = ImGui.GetIO().DisplaySize;
        ImGui.SetNextWindowPos(
            new Vector2(display.X / 2, display.Y / 2),
            ImGuiCond.FirstUseEver,
            new Vector2(0.5f, 0.5f));

        using var window = UpdateWindowScope.Begin(
            _loc.Get("updater.title"),
            ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoSavedSettings);

        if (!window.Visible)
            return;

        switch (snapshot.Stage)
        {
            case UpdateStage.Checking:
                ImGui.TextWrapped(string.IsNullOrWhiteSpace(snapshot.Message)
                    ? _loc.Get("updater.checking")
                    : snapshot.Message);
                break;

            case UpdateStage.Choosing:
                DrawChoosing(snapshot);
                break;

            case UpdateStage.Downloading:
                DrawDownloading(snapshot);
                break;

            case UpdateStage.Applying:
                ImGui.TextWrapped(_loc.Get("updater.applying"));
                if (!string.IsNullOrWhiteSpace(snapshot.Message))
                    ImGui.TextWrapped(snapshot.Message);
                break;

            case UpdateStage.Failed:
                DrawFailed(snapshot);
                break;
        }
    }

    private void DrawChoosing(UpdateSnapshot snapshot)
    {
        ImGui.TextWrapped(_loc.Get("updater.choose"));
        if (!string.IsNullOrWhiteSpace(snapshot.ReleaseVersion))
        {
            ImGui.TextUnformatted(string.Format(_loc.Get("updater.installedNow"), snapshot.ReleaseVersion));
        }

        ImGui.Separator();
        foreach (var option in snapshot.Versions)
        {
            var selected = string.Equals(option.Version, snapshot.SelectedVersion, StringComparison.Ordinal);
            if (ImGui.RadioButton(option.Version, selected))
                _service.SelectVersion(option.Version);

            if (option.IsLatest)
            {
                ImGui.SameLine();
                ImGui.TextUnformatted(_loc.Get("updater.latestTag"));
            }

            if (option.IsInstalled)
            {
                ImGui.SameLine();
                ImGui.TextUnformatted(_loc.Get("updater.installedTag"));
            }

            if (option.FileCount > 0)
            {
                ImGui.SameLine();
                ImGui.TextUnformatted(string.Format(
                    _loc.Get("updater.versionMeta"),
                    option.FileCount,
                    UpdateManifestParser.FormatSize(option.TotalBytes)));
            }
        }

        ImGui.Separator();
        DrawOptionalModules(snapshot);

        ImGui.Separator();
        var loadOnly = snapshot.SelectedVersion is not null
            && string.Equals(snapshot.SelectedVersion, snapshot.ReleaseVersion, StringComparison.Ordinal);
        if (ImGui.Button(_loc.Get(loadOnly ? "updater.loadSelected" : "updater.updateAndLoad")))
            _service.ConfirmSelection();

        if (snapshot.CanContinueWithLocal)
        {
            ImGui.SameLine();
            if (ImGui.Button(_loc.Get("updater.continue")))
                _service.ContinueWithLocal();
        }

        ImGui.SameLine();
        if (ImGui.Button(_loc.Get("updater.refresh")))
            _service.Retry();

        ImGui.Separator();
        ImGui.TextWrapped(_loc.Get("updater.chooseHint"));
    }

    // 可选内容包：只有勾选的包会被下载/保留；取消勾选会在本次更新中删除其受管文件。
    private void DrawOptionalModules(UpdateSnapshot snapshot)
    {
        if (snapshot.OptionalModules.Count == 0)
            return;

        ImGui.TextUnformatted(_loc.Get("updater.optionalTitle"));
        foreach (var module in snapshot.OptionalModules)
        {
            var selected = module.IsSelected;
            if (ImGui.Checkbox(_loc.Get(module.DisplayKey), ref selected))
                _service.SetOptionalModuleEnabled(module.Id, selected);

            if (module.FileCount > 0)
            {
                ImGui.SameLine();
                ImGui.TextUnformatted(string.Format(
                    _loc.Get("updater.optionalMeta"),
                    module.FileCount,
                    UpdateManifestParser.FormatSize(module.SizeBytes)));
            }
        }

        ImGui.TextWrapped(_loc.Get("updater.optionalHint"));
    }

    private void DrawDownloading(UpdateSnapshot snapshot)
    {
        ImGui.TextWrapped(_loc.Get("updater.downloading"));

        var overlay = snapshot.TotalBytes > 0
            ? string.Format(_loc.Get("updater.percent"), snapshot.Progress * 100)
            : string.Empty;

        ImGui.ProgressBar((float)snapshot.Progress, new Vector2(-1, 20), overlay);
        ImGui.TextUnformatted(string.Format(_loc.Get("updater.files"), snapshot.CompletedFiles, snapshot.TotalFiles));
        ImGui.TextUnformatted(string.Format(
            _loc.Get("updater.bytes"),
            UpdateManifestParser.FormatSize(snapshot.CompletedBytes),
            UpdateManifestParser.FormatSize(snapshot.TotalBytes)));

        if (!string.IsNullOrWhiteSpace(snapshot.CurrentFile))
            ImGui.TextWrapped(string.Format(_loc.Get("updater.current"), snapshot.CurrentFile));

        if (snapshot.CanContinueWithLocal && ImGui.Button(_loc.Get("updater.cancel")))
            _service.ContinueWithLocal();
    }

    private void DrawFailed(UpdateSnapshot snapshot)
    {
        ImGui.TextWrapped(_loc.Get("updater.failed"));

        if (!string.IsNullOrWhiteSpace(snapshot.Error))
            ImGui.TextWrapped(snapshot.Error);

        if (snapshot.CanRetry && ImGui.Button(_loc.Get("updater.retry")))
            _service.Retry();

        if (snapshot.CanContinueWithLocal)
        {
            ImGui.SameLine();
            if (ImGui.Button(_loc.Get("updater.continue")))
                _service.ContinueWithLocal();
        }

        ImGui.Separator();
        ImGui.TextWrapped(string.Format(_loc.Get("updater.log"), snapshot.LogPath));
    }
}

// ImGui.Begin/End 必须成对；Loader 不能引用 AEAssist4.ImGuiEx，因此这一个包装器
// 负责唯一的配对并显式豁免 AEAS0009。
internal readonly ref struct UpdateWindowScope
{
    private readonly bool _visible;

    private UpdateWindowScope(bool visible)
    {
        _visible = visible;
    }

    public bool Visible => _visible;

    [SuppressMessage(
        "AEAssist4",
        "AEAS0009",
        Justification = "Loader has no AEAssist4.ImGuiEx reference; this scope owns the single ImGui.Begin/End pair.")]
    public static UpdateWindowScope Begin(string name, ImGuiWindowFlags flags) => new(ImGui.Begin(name, flags));

    [SuppressMessage(
        "AEAssist4",
        "AEAS0009",
        Justification = "Loader has no AEAssist4.ImGuiEx reference; this scope owns the single ImGui.Begin/End pair.")]
    public void Dispose() => ImGui.End();
}
