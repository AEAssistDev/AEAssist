using AEAssist4.CombatRoutine.Repository;
using AEAssist4.ImGuiEx.Controls;
using AEAssist4.ImGuiEx.Primitives;
using PageUi = AEAssist4.Framework.Windows.PageUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace AEAssist4.CombatRoutine;

// RotationPanel 的时间轴仓库页签：填写 GitHub / Gitee 地址后自动检测清单、比对版本、下载安装，并可直接用编辑器打开。
internal sealed partial class RotationPanel
{
    private string _timelineRepoUrlInput = string.Empty;
    private string _timelineRepoLabelInput = string.Empty;
    private string? _timelineRepoAddError;
    private bool _timelineRepoInitialProbeTriggered;
    private readonly Dictionary<string, UiDangerButtonState> _timelineRepoRemoveStates = new(StringComparer.Ordinal);
    private readonly Dictionary<string, UiDangerButtonState> _timelineRepoUninstallStates = new(StringComparer.Ordinal);

    /// <summary>绘制外部时间轴仓库管理界面。</summary>
    public void DrawTimelineRepositories()
    {
        if (_timelineRepositoryService is null)
            return;

        if (!_timelineRepoInitialProbeTriggered)
        {
            _timelineRepoInitialProbeTriggered = true;
            _timelineRepositoryService.ProbeAllSources();
        }

        var snapshot = _timelineRepositoryService.Snapshot;

        PageUi.Label(App.Loc("combat.timeline_repo_root", _timelineRepositoryService.TimelinesRoot)); // 时间轴目录：{0}

        if (PageUi.Button(App.Loc("combat.repo_refresh_all"))) // 全部刷新
            _timelineRepositoryService.ProbeAllSources();

        PageUi.RowEnd(() =>
        {
            if (PageUi.Button(App.Loc("combat.timeline_repo_open_folder"))) // 打开时间轴目录
                OpenTimelinesDirectory(_timelineRepositoryService.TimelinesRoot);
        });

        if (!string.IsNullOrWhiteSpace(_studioLaunchError))
            PageUi.ErrorBox(_studioLaunchError);

        PageUi.Muted(App.Loc("combat.timeline_repo_effect_hint")); // 安装或更新后，下一次进入副本时生效。

        PageUi.Divider();
        DrawAddTimelineRepositoryForm();
        PageUi.Divider();

        if (snapshot.Sources.Count == 0)
        {
            PageUi.Muted(App.Loc("combat.timeline_repo_empty")); // 尚未配置外部时间轴仓库，请在上方填写 GitHub 或 Gitee 仓库地址。
            return;
        }

        DrawTimelineRepositoryTable(snapshot);
    }

    private void DrawAddTimelineRepositoryForm()
    {
        PageUi.Label(App.Loc("combat.timeline_repo_add_title")); // 添加外部时间轴仓库

        PageUi.Width(360f, () =>
        {
            _ = PageUi.Input(App.Loc("combat.timeline_repo_url_label") + "##ExternalTimelineRepoUrl", ref _timelineRepoUrlInput, 512); // 仓库地址
        });
        PageUi.Tip(App.Loc("combat.timeline_repo_url_hint")); // 支持 GitHub / Gitee 仓库地址；仓库根目录需带 timeline-repo.json

        PageUi.Width(240f, () =>
        {
            _ = PageUi.Input(App.Loc("combat.timeline_repo_name_label") + "##ExternalTimelineRepoLabel", ref _timelineRepoLabelInput, 64); // 备注名（可选）
        });

        if (PageUi.Button(App.Loc("combat.timeline_repo_add_btn"))) // 添加并检测
        {
            if (_timelineRepositoryService!.AddSource(_timelineRepoUrlInput, _timelineRepoLabelInput, out var error))
            {
                _timelineRepoUrlInput = string.Empty;
                _timelineRepoLabelInput = string.Empty;
                _timelineRepoAddError = null;
            }
            else
            {
                _timelineRepoAddError = error;
            }
        }

        if (!string.IsNullOrWhiteSpace(_timelineRepoAddError))
            PageUi.ErrorBox(_timelineRepoAddError);
    }

    private void DrawTimelineRepositoryTable(TimelineRepositorySnapshot snapshot)
    {
        using var table = PageUi.Table("##TimelineRepos", 6,
            ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp);
        if (!table)
            return;

        PageUi.Header(App.Loc("combat.timeline_repo_col_repo"));   // 仓库
        PageUi.Header(App.Loc("combat.timeline_repo_col_id"));     // 目录
        PageUi.Header(App.Loc("combat.timeline_repo_col_remote")); // 远端版本
        PageUi.Header(App.Loc("combat.timeline_repo_col_local"));  // 本地版本
        PageUi.Header(App.Loc("combat.timeline_repo_col_status")); // 状态
        PageUi.Header(App.Loc("combat.timeline_repo_col_actions")); // 操作
        PageUi.Headers();

        foreach (var source in snapshot.Sources)
        {
            using var rowScope = PageUi.Id(source.Url);
            PageUi.Row();

            PageUi.Column();
            PageUi.Label(!string.IsNullOrWhiteSpace(source.DisplayName) ? source.DisplayName : source.Label);
            PageUi.Tip(source.Url);

            PageUi.Column();
            PageUi.Label(string.IsNullOrWhiteSpace(source.RepositoryId) ? "-" : source.RepositoryId);

            PageUi.Column();
            PageUi.Label(FormatTimelineVersion(source.RemoteVersion));

            PageUi.Column();
            PageUi.Label(FormatTimelineVersion(source.LocalVersion));

            PageUi.Column();
            DrawTimelineRepositoryStatus(source);

            PageUi.Column();
            DrawTimelineRepositoryActions(source);
        }
    }

    private string FormatTimelineVersion(string? version)
        => string.IsNullOrWhiteSpace(version) ? "-" : version;

    private static void DrawTimelineRepositoryStatus(TimelineRepositorySourceState source)
    {
        switch (source.State)
        {
            case TimelineRepositoryState.Probing:
                PageUi.Info(App.Loc("combat.timeline_repo_status_probing")); // 检测中…
                break;
            case TimelineRepositoryState.Installing:
                PageUi.Info(App.Loc("combat.timeline_repo_status_installing")); // 安装中…
                break;
            case TimelineRepositoryState.Ready:
                PageUi.Success(App.Loc("combat.timeline_repo_status_ready")); // 可安装
                break;
            case TimelineRepositoryState.Installed:
                PageUi.Success(App.Loc("combat.timeline_repo_status_installed")); // 已安装
                break;
            case TimelineRepositoryState.UpdateAvailable:
                PageUi.Warning(App.Loc("combat.timeline_repo_status_update")); // 可更新
                break;
            case TimelineRepositoryState.Failed:
                PageUi.Error(App.Loc("combat.timeline_repo_status_failed")); // 失败
                if (!string.IsNullOrWhiteSpace(source.Error))
                    PageUi.Tip(source.Error);
                break;
            default:
                PageUi.Muted(App.Loc("combat.timeline_repo_status_idle")); // 未检测
                break;
        }
    }

    private void DrawTimelineRepositoryActions(TimelineRepositorySourceState source)
    {
        var busy = source.State is TimelineRepositoryState.Probing or TimelineRepositoryState.Installing;
        var canInstall = !busy
            && source.State is TimelineRepositoryState.Ready or TimelineRepositoryState.UpdateAvailable or TimelineRepositoryState.Installed
            && !string.IsNullOrWhiteSpace(source.RepositoryId);

        using (PageUi.Disabled(!canInstall))
        {
            var label = source.Installed
                ? App.Loc("combat.timeline_repo_update")  // 更新
                : App.Loc("combat.timeline_repo_install"); // 安装
            if (PageUi.Button(label))
                _timelineRepositoryService!.InstallSource(source.Url);
        }

        if (source.Installed)
        {
            PageUi.RowEnd(() =>
            {
                if (PageUi.Button(App.Loc("combat.timeline_repo_open_editor"))) // 编辑器打开
                    OpenTimelineStudioForRepository(source.RepositoryId!);
            });

            PageUi.RowEnd(() =>
            {
                if (DrawTimelineRepoDangerAction(
                        _timelineRepoUninstallStates,
                        source.Url,
                        App.Loc("combat.repo_uninstall"), // 卸载
                        App.Loc("combat.repo_uninstall_confirm"), // 确认卸载
                        NowMs()))
                {
                    _timelineRepositoryService!.Uninstall(source.RepositoryId!);
                }
            });
        }

        PageUi.RowEnd(() =>
        {
            if (DrawTimelineRepoDangerAction(
                    _timelineRepoRemoveStates,
                    source.Url,
                    App.Loc("combat.repo_remove"), // 移除
                    App.Loc("combat.repo_remove_confirm"), // 确认移除
                    NowMs()))
            {
                _timelineRepositoryService!.RemoveSource(source.Url);
            }
        });
    }

    private static bool DrawTimelineRepoDangerAction(
        Dictionary<string, UiDangerButtonState> states,
        string key,
        string label,
        string confirmLabel,
        long nowMs)
    {
        states.TryGetValue(key, out var state);
        var confirmed = PageUi.Danger(label, confirmLabel, ref state, nowMs);
        states[key] = state;
        return confirmed;
    }

    /// <summary>用时间轴编辑器打开指定仓库目录，并优先载入第一个副本轴文件。</summary>
    private void OpenTimelineStudioForRepository(string repositoryId)
    {
        var repositoryDirectory = _timelineRepositoryService?.ResolveRepositoryDirectory(repositoryId);
        if (string.IsNullOrWhiteSpace(repositoryDirectory) || !Directory.Exists(repositoryDirectory))
        {
            _studioLaunchError = App.Loc("combat.timeline_repo_dir_missing", repositoryId); // 仓库目录不存在：{0}
            return;
        }

        var encounter = FindFirstTimelineFile(Path.Combine(repositoryDirectory, "encounters"), "*.encounter.json");
        var job = encounter is null ? FindFirstTimelineFile(Path.Combine(repositoryDirectory, "jobs"), "*.job.json") : null;
        OpenTimelineStudioDirectory(repositoryDirectory, encounter, job);
    }

    private static string? FindFirstTimelineFile(string directory, string pattern)
    {
        if (!Directory.Exists(directory))
            return null;

        try
        {
            return Directory.EnumerateFiles(directory, pattern, SearchOption.AllDirectories)
                .Order(StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
