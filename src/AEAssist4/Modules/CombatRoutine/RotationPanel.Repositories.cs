using AEAssist4.CombatRoutine.Repository;
using AEAssist4.ImGuiEx.Controls;
using AEAssist4.ImGuiEx.Primitives;
using PageUi = AEAssist4.Framework.Windows.PageUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace AEAssist4.CombatRoutine;

// RotationPanel 的外部 ACR 仓库页签：配置 GitHub/Gitee/直链仓库地址、按需探查清单、下载/更新/卸载并热重载 ACR。
internal sealed partial class RotationPanel
{
    private string _repoUrlInput = string.Empty;
    private string _repoLabelInput = string.Empty;
    private string _repoPackageSearch = string.Empty;
    private string? _repoAddError;
    private bool _repoInitialProbeTriggered;
    private readonly Dictionary<string, UiDangerButtonState> _removeSourceDangerStates = new(StringComparer.Ordinal);
    private readonly Dictionary<string, UiDangerButtonState> _uninstallPkgDangerStates = new(StringComparer.Ordinal);
    private readonly List<AcrRepositoryPackage> _filteredRepoPackages = [];

    /// <summary>绘制外部 ACR 仓库管理与按需下载界面。</summary>
    public void DrawRepositories()
    {
        if (_repositoryService is null)
            return;

        if (!_repoInitialProbeTriggered)
        {
            _repoInitialProbeTriggered = true;
            _repositoryService.ProbeAllSources();
        }

        var snapshot = _repositoryService.Snapshot;
        var acrRoot = _rotationManager.AcrRootDirectory;

        PageUi.Label(App.Loc("combat.acr_root", acrRoot)); // ACR 目录：{0}

        if (PageUi.Button(App.Loc("combat.repo_refresh_all"))) // 全部刷新
            _repositoryService.ProbeAllSources();

        PageUi.RowEnd(() =>
        {
            if (PageUi.Button(App.Loc("combat.repo_open_acr_dir"))) // 打开 ACR 目录
                OpenTimelinesDirectory(acrRoot);
        });

        PageUi.Divider();
        DrawAddRepositoryForm();
        PageUi.Divider();

        if (snapshot.Sources.Count == 0)
        {
            PageUi.Muted(App.Loc("combat.repo_empty")); // 尚未配置外部 ACR 仓库，请在上方填写 GitHub、Gitee 或清单地址。
            return;
        }

        _ = PageUi.Search("##RepoPackageSearch", App.Loc("combat.repo_search_hint"), ref _repoPackageSearch, 128, logicalWidth: 280f); // 搜索包名、职业或说明
        PageUi.Space();

        var query = _repoPackageSearch.Trim();
        var shownSources = 0;
        foreach (var source in snapshot.Sources)
        {
            if (DrawRepositorySource(source, snapshot, query))
                shownSources++;
        }

        if (query.Length > 0 && shownSources == 0)
            PageUi.Muted(App.Loc("combat.repo_no_matches")); // 没有匹配搜索条件的 ACR 包
    }

    private void DrawAddRepositoryForm()
    {
        PageUi.Label(App.Loc("combat.repo_add_title")); // 添加外部 ACR 仓库

        PageUi.Width(360f, () =>
        {
            _ = PageUi.Input(App.Loc("combat.repo_url_label") + "##ExternalAcrRepoUrl", ref _repoUrlInput, 512); // 仓库地址
        });
        PageUi.Tip(App.Loc("combat.repo_url_hint")); // 支持 GitHub、Gitee 仓库地址或直链 acr-repo.json

        PageUi.Width(240f, () =>
        {
            _ = PageUi.Input(App.Loc("combat.repo_name_label") + "##ExternalAcrRepoLabel", ref _repoLabelInput, 64); // 备注名（可选）
        });

        if (PageUi.Button(App.Loc("combat.repo_add_btn"))) // 添加并探查
        {
            if (_repositoryService!.AddSource(_repoUrlInput, _repoLabelInput, out var error))
            {
                _repoUrlInput = string.Empty;
                _repoLabelInput = string.Empty;
                _repoAddError = null;
            }
            else
            {
                _repoAddError = error;
            }
        }

        if (!string.IsNullOrWhiteSpace(_repoAddError))
            PageUi.ErrorBox(_repoAddError);
    }

    private bool DrawRepositorySource(AcrSourceSnapshot source, AcrRepositorySnapshot snapshot, string query)
    {
        List<AcrRepositoryPackage>? filtered = null;
        if (query.Length > 0 && source.Manifest is { Packages.Count: > 0 } m)
        {
            _filteredRepoPackages.Clear();
            for (var i = 0; i < m.Packages.Count; i++)
            {
                var pkg = m.Packages[i];
                if (PackageMatchesQuery(pkg, query))
                    _filteredRepoPackages.Add(pkg);
            }

            if (_filteredRepoPackages.Count == 0)
                return false;
            filtered = _filteredRepoPackages;
        }

        using var scope = PageUi.Id(source.Url);
        PageUi.Tree($"{source.Label}##source-node", () =>
        {
            PageUi.Muted(source.Url);
            PageUi.RowEnd(() => DrawSourceStatusBadge(source));
            using (PageUi.Disabled(source.State == AcrSourceProbeState.Probing))
            {
                if (PageUi.Button(App.Loc("combat.repo_refresh"))) // 刷新
                    _repositoryService!.ProbeSource(source.Url);
            }
            PageUi.RowEnd(() =>
            {
                if (DrawDangerAction(
                        _removeSourceDangerStates,
                        source.Url,
                        App.Loc("combat.repo_remove"), // 移除
                        App.Loc("combat.repo_remove_confirm"), // 确认移除
                        NowMs()))
                {
                    _repositoryService!.RemoveSource(source.Url);
                }
            });

            if (source.State == AcrSourceProbeState.Failed && !string.IsNullOrWhiteSpace(source.Error))
                PageUi.Error(source.Error);

            if (source.Manifest is not { } manifest)
                return;

            if (!string.IsNullOrWhiteSpace(manifest.Name) || !string.IsNullOrWhiteSpace(manifest.Author))
                PageUi.Muted($"{manifest.Name ?? source.Label} ({manifest.Author ?? "-"})");

            if (manifest.Packages.Count == 0)
            {
                PageUi.Muted(App.Loc("combat.repo_no_packages")); // 该仓库清单中没有可用的 ACR 包。
                return;
            }

            DrawRepositoryPackagesTable(source.Url, filtered ?? manifest.Packages, snapshot);
        }, ImGuiTreeNodeFlags.DefaultOpen);
        return true;
    }

    private static bool PackageMatchesQuery(AcrRepositoryPackage pkg, string query)
    {
        if (pkg.FolderName.Contains(query, StringComparison.OrdinalIgnoreCase))
            return true;
        if (pkg.DisplayName is not null && pkg.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase))
            return true;
        if (pkg.Description is not null && pkg.Description.Contains(query, StringComparison.OrdinalIgnoreCase))
            return true;
        for (var i = 0; i < pkg.Jobs.Count; i++)
        {
            if (pkg.Jobs[i].Contains(query, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static bool DrawDangerAction(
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

    private void DrawRepositoryPackagesTable(
        string sourceUrl,
        IReadOnlyList<AcrRepositoryPackage> packages,
        AcrRepositorySnapshot snapshot)
    {
        using var table = PageUi.Table("##RepoPackages", 5, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp);
        if (!table)
            return;

        PageUi.Header(App.Loc("combat.repo_col_package")); // ACR 包
        PageUi.Header(App.Loc("combat.repo_col_jobs"));    // 职业
        PageUi.Header(App.Loc("combat.repo_col_version")); // 版本
        PageUi.Header(App.Loc("combat.repo_col_status"));  // 状态
        PageUi.Header(App.Loc("combat.repo_col_actions")); // 操作
        PageUi.Headers();

        foreach (var pkg in packages)
        {
            using var rowScope = PageUi.Id(pkg.FolderName);
            PageUi.Row();

            PageUi.Column();
            PageUi.Label(pkg.DisplayName ?? pkg.FolderName);
            if (!string.IsNullOrWhiteSpace(pkg.Description))
                PageUi.Tip(pkg.Description);

            PageUi.Column();
            PageUi.Label(pkg.Jobs.Count > 0 ? string.Join(", ", pkg.Jobs) : "-");

            PageUi.Column();
            var remoteVersion = string.IsNullOrWhiteSpace(pkg.Version) ? "-" : pkg.Version;
            var installed = snapshot.InstalledByFolder.TryGetValue(pkg.FolderName, out var inst) ? inst : null;
            if (installed is not null)
            {
                var localVersion = string.IsNullOrWhiteSpace(installed.Version) ? App.Loc("combat.repo_local_unknown_ver") : installed.Version; // 本地未知版本
                PageUi.Label($"{remoteVersion} ({localVersion})");
            }
            else
            {
                PageUi.Label(remoteVersion);
            }

            PageUi.Column();
            var compatible = AcrRepositoryManifest.IsContractCompatible(pkg.ContractVersion);
            var op = snapshot.OperationsByFolder.TryGetValue(pkg.FolderName, out var opStatus) ? opStatus : null;
            DrawPackageStatusCell(compatible, installed, pkg.Version, op);

            PageUi.Column();
            DrawPackageActionCell(sourceUrl, pkg, compatible, installed, op);
        }
    }

    private static void DrawSourceStatusBadge(AcrSourceSnapshot source)
    {
        switch (source.State)
        {
            case AcrSourceProbeState.Probing:
                PageUi.Info(App.Loc("combat.repo_status_probing")); // 探查中…
                break;
            case AcrSourceProbeState.Ready:
                PageUi.Success(App.Loc("combat.repo_status_ready", source.Manifest?.Packages.Count ?? 0)); // 就绪（{0} 个包）
                break;
            case AcrSourceProbeState.Failed:
                PageUi.Error(App.Loc("combat.repo_status_failed")); // 探查失败
                break;
            default:
                PageUi.Warning(App.Loc("combat.repo_status_idle")); // 未探查
                break;
        }
    }

    private static void DrawPackageStatusCell(
        bool compatible,
        AcrInstalledPackageInfo? installed,
        string? remoteVersion,
        AcrPackageOperationStatus? op)
    {
        if (op is { State: AcrPackageOperationState.Downloading })
        {
            PageUi.Info(App.Loc("combat.repo_op_downloading")); // 下载中…
            return;
        }

        if (op is { State: AcrPackageOperationState.Installing })
        {
            PageUi.Info(App.Loc("combat.repo_op_installing")); // 安装中…
            return;
        }

        if (op is { State: AcrPackageOperationState.Uninstalling })
        {
            PageUi.Info(App.Loc("combat.repo_op_uninstalling")); // 卸载中…
            return;
        }

        if (op is { State: AcrPackageOperationState.Failed })
        {
            PageUi.Error(App.Loc("combat.repo_op_failed")); // 失败
            if (!string.IsNullOrWhiteSpace(op.Error))
                PageUi.Tip(op.Error);
            return;
        }

        if (!compatible)
        {
            PageUi.Error(App.Loc("combat.repo_incompatible")); // 契约不兼容
            return;
        }

        if (installed is null)
        {
            PageUi.Muted(App.Loc("combat.repo_not_installed")); // 未安装
            return;
        }

        if (!string.IsNullOrWhiteSpace(remoteVersion)
            && !string.IsNullOrWhiteSpace(installed.Version)
            && !string.Equals(remoteVersion, installed.Version, StringComparison.OrdinalIgnoreCase))
        {
            PageUi.Warning(App.Loc("combat.repo_update_available")); // 可更新
            return;
        }

        PageUi.Success(App.Loc("combat.repo_installed")); // 已安装
    }

    private void DrawPackageActionCell(
        string sourceUrl,
        AcrRepositoryPackage pkg,
        bool compatible,
        AcrInstalledPackageInfo? installed,
        AcrPackageOperationStatus? op)
    {
        var busy = op is { State: AcrPackageOperationState.Downloading or AcrPackageOperationState.Installing or AcrPackageOperationState.Uninstalling };

        using (PageUi.Disabled(busy || !compatible))
        {
            var actionLabel = installed is null
                ? App.Loc("combat.repo_download") // 下载
                : App.Loc("combat.repo_update");  // 更新
            if (PageUi.Button(actionLabel))
                _repositoryService!.InstallPackage(sourceUrl, pkg.FolderName);
        }

        if (installed is not null)
        {
            PageUi.RowEnd(() =>
            {
                using var disabled = PageUi.Disabled(busy);
                if (DrawDangerAction(
                        _uninstallPkgDangerStates,
                        pkg.FolderName,
                        App.Loc("combat.repo_uninstall"), // 卸载
                        App.Loc("combat.repo_uninstall_confirm"), // 确认卸载
                        NowMs()))
                {
                    _repositoryService!.UninstallPackage(pkg.FolderName);
                }
            });
        }
    }
}
