using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace AEAssist4.Loader.Updater;

// 浮岛风格启动管理器窗口：Core 与各可选内容包独立展示状态、独立更新/卸载，最后手动启动。
internal sealed class UpdateWindow
{
    private readonly RuntimeUpdateService _service;
    private readonly LoaderLocalization _loc;
    private readonly LoaderTheme _theme = new();
    private float _lastScale;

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

        // 检查阶段很快完成时不闪窗；版本管理与失败画面必须常驻。
        if (snapshot.Stage == UpdateStage.Checking
            && UpdateClock.UtcDateTime - snapshot.StartedUtc < TimeSpan.FromMilliseconds(700))
        {
            return;
        }

        var scale = LoaderTheme.Scale;
        ImGui.SetNextWindowSizeConstraints(new Vector2(560f * scale, 520f * scale), new Vector2(1100f * scale, 960f * scale));
        var sizeCond = _lastScale > 0f && MathF.Abs(scale - _lastScale) > 0.01f
            ? ImGuiCond.Always
            : ImGuiCond.FirstUseEver;
        ImGui.SetNextWindowSize(new Vector2(660f * scale, 580f * scale), sizeCond);
        _lastScale = scale;

        var display = ImGui.GetIO().DisplaySize;
        ImGui.SetNextWindowPos(
            new Vector2(display.X * 0.5f, display.Y * 0.5f),
            ImGuiCond.FirstUseEver,
            new Vector2(0.5f, 0.5f));

        using var theme = LoaderTheme.Push();
        using var window = UpdateWindowScope.Begin(
            _loc.Get("updater.title"),
            ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoSavedSettings);

        if (!window.Visible)
            return;

        switch (snapshot.Stage)
        {
            case UpdateStage.Checking:
                DrawChecking(snapshot);
                break;

            case UpdateStage.Ready:
                DrawReady(snapshot);
                break;

            case UpdateStage.Failed:
                DrawFailed(snapshot);
                break;
        }
    }

    private void DrawChecking(UpdateSnapshot snapshot)
    {
        DrawHeader(snapshot, allowRefresh: false);

        _theme.DrawCard("checking", LoaderTheme.Border, LoaderTheme.CardBg, () =>
        {
            ImGui.TextWrapped(string.IsNullOrWhiteSpace(snapshot.Message)
                ? _loc.Get("updater.checking")
                : snapshot.Message);
            ImGui.Spacing();
            LoaderTheme.DrawProgressBar(0, indeterminate: true);
            ImGui.Spacing();
            LoaderTheme.DrawMutedWrapped(_loc.Get("updater.checkingHint"));

            if (snapshot.CanContinueWithLocal)
            {
                ImGui.Spacing();
                if (LoaderTheme.DrawSecondaryButton(_loc.Get("updater.continue")))
                    _service.LaunchLocal();
            }
        });
    }

    private void DrawReady(UpdateSnapshot snapshot)
    {
        var busy = snapshot.ActiveOperation is not null;

        DrawHeader(snapshot, allowRefresh: !busy);
        DrawLoaderCard(snapshot, busy);
        DrawCoreCard(snapshot, busy);
        DrawOptionalModulesSection(snapshot, busy);
        DrawFeedbackBanner(snapshot);
        DrawFooter(snapshot, busy);
    }

    private void DrawHeader(UpdateSnapshot snapshot, bool allowRefresh)
    {
        var scale = LoaderTheme.Scale;
        var summary = !string.IsNullOrWhiteSpace(snapshot.ReleaseVersion)
            ? string.Format(_loc.Get("updater.installedSummary"), snapshot.ReleaseVersion)
            : _loc.Get("updater.notInstalledSummary");

        var refreshLabel = _loc.Get("updater.refresh");
        var buttonW = ImGui.CalcTextSize(refreshLabel).X + ImGui.GetStyle().FramePadding.X * 2f;

        using (ImRaii.Group())
        {
            LoaderTheme.DrawMutedText(_loc.Get("updater.subtitle"));
            if (!string.IsNullOrWhiteSpace(snapshot.LoaderVersion))
            {
                ImGui.SameLine();
                LoaderTheme.DrawMutedText("·");
                ImGui.SameLine();
                LoaderTheme.DrawMutedText(string.Format(_loc.Get("updater.loaderVersionTag"), snapshot.LoaderVersion));
            }
            ImGui.SameLine();
            LoaderTheme.DrawMutedText("·");
            ImGui.SameLine();
            ImGui.TextUnformatted(summary);
        }

        if (snapshot.Stage == UpdateStage.Ready)
        {
            ImGui.SameLine(MathF.Max(1f, ImGui.GetWindowContentRegionMax().X - buttonW));
            using (LoaderDisabledScope.Begin(!allowRefresh))
            {
                if (LoaderTheme.DrawSecondaryButton(refreshLabel, new Vector2(buttonW, 0f)))
                    _service.Refresh();
            }
        }

        ImGui.Dummy(new Vector2(0f, 4f * scale));
    }

    private void DrawLoaderCard(UpdateSnapshot snapshot, bool busy)
    {
        var loader = snapshot.Loader;
        var hasError = !string.IsNullOrWhiteSpace(snapshot.LoaderError);
        if (!hasError && (loader is null || (loader.State == LoaderUpdateState.UpToDate && !loader.RequiresReloadForSelectedCore)))
            return;

        var borderColor = hasError
            ? LoaderTheme.Error with { W = 0.65f }
            : loader?.RequiresReloadForSelectedCore == true
                ? LoaderTheme.Warning with { W = 0.60f }
                : loader?.State == LoaderUpdateState.PendingReload
                    ? LoaderTheme.Success with { W = 0.55f }
                    : LoaderTheme.Accent with { W = 0.50f };

        _theme.DrawCard("loader-self", borderColor, LoaderTheme.SubtleBg, () =>
        {
            var availW = MathF.Max(1f, ImGui.GetContentRegionAvail().X);
            var padX = ImGui.GetStyle().FramePadding.X * 2f;

            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(_loc.Get("updater.loader.title"));

            ImGui.SameLine();
            var (badgeText, badgeColor) = hasError
                ? (_loc.Get("updater.loader.stateFailed"), LoaderTheme.Error)
                : loader?.RequiresReloadForSelectedCore == true
                    ? (_loc.Get("updater.loader.stateReloadRequired"), LoaderTheme.Warning)
                    : loader?.State == LoaderUpdateState.PendingReload
                        ? (_loc.Get("updater.loader.statePendingReload"), LoaderTheme.Success)
                        : (_loc.Get("updater.loader.stateUpdateAvailable"), LoaderTheme.Accent);
            LoaderTheme.DrawStatusPill(badgeText, badgeColor);

            var actionLabel = hasError
                ? _loc.Get("updater.retry")
                : loader?.State == LoaderUpdateState.UpdateAvailable
                    ? _loc.Get("updater.loader.actionUpdate")
                    : null;

            if (actionLabel is not null)
            {
                var actionW = ImGui.CalcTextSize(actionLabel).X + padX;
                ImGui.SameLine(MathF.Max(1f, availW - actionW));
                using (LoaderDisabledScope.Begin(busy || snapshot.IsLoadingManifest))
                {
                    if (LoaderTheme.DrawSecondaryButton(actionLabel, new Vector2(actionW, 0f)))
                        _service.UpdateLoaderOnly();
                }
            }

            if (hasError)
            {
                using var errColor = ImRaii.PushColor(ImGuiCol.Text, LoaderTheme.Error);
                ImGui.TextWrapped(snapshot.LoaderError!);
                return;
            }

            var targetVer = loader?.TargetVersion ?? snapshot.SelectedVersion ?? string.Empty;
            if (loader?.RequiresReloadForSelectedCore == true)
            {
                var key = loader.State switch
                {
                    LoaderUpdateState.PendingReload => "updater.loader.reloadRequiredPending",
                    LoaderUpdateState.UpdateAvailable => "updater.loader.reloadRequiredUpdate",
                    _ => "updater.loader.reloadRequiredManual",
                };
                ImGui.TextWrapped(string.Format(_loc.Get(key), targetVer));
            }
            else if (loader?.State == LoaderUpdateState.PendingReload)
            {
                LoaderTheme.DrawMutedWrapped(string.Format(_loc.Get("updater.loader.pendingReload"), targetVer));
            }
            else if (loader is not null)
            {
                LoaderTheme.DrawMutedWrapped(string.Format(
                    _loc.Get("updater.loader.availableHint"),
                    targetVer,
                    UpdateManifestParser.FormatSize(loader.PendingBytes),
                    loader.PendingFiles));
            }
        }, gapLogical: 8f);
    }

    private void DrawCoreCard(UpdateSnapshot snapshot, bool busy)
    {
        var core = snapshot.Core;
        var borderColor = core?.State switch
        {
            CoreModuleState.PendingLaunch => LoaderTheme.Success with { W = 0.55f },
            CoreModuleState.UpdateAvailable or CoreModuleState.NeedsRepair => LoaderTheme.Accent with { W = 0.45f },
            CoreModuleState.NotInstalled => LoaderTheme.Warning with { W = 0.45f },
            _ => LoaderTheme.Border,
        };

        _theme.DrawCard("core", borderColor, LoaderTheme.CardBg, () =>
        {
            var scale = LoaderTheme.Scale;
            var availW = MathF.Max(1f, ImGui.GetContentRegionAvail().X);

            // 第一行：标题 + 语义状态胶囊 + 目标版本下拉框
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(_loc.Get("updater.core.title"));

            if (core is not null)
            {
                ImGui.SameLine();
                var (pillText, pillColor) = GetCoreBadge(core.State);
                LoaderTheme.DrawStatusPill(pillText, pillColor);
            }

            var comboWidth = MathF.Min(210f * scale, availW * 0.42f);
            ImGui.SameLine(MathF.Max(1f, availW - comboWidth));
            DrawVersionCombo(snapshot, comboWidth, busy);

            LoaderTheme.DrawMutedText(_loc.Get("updater.core.desc"));
            ImGui.Spacing();

            if (snapshot.IsLoadingManifest || core is null)
            {
                LoaderTheme.DrawMutedText(_loc.Get("updater.loadingManifest"));
                LoaderTheme.DrawProgressBar(0, indeterminate: true, heightLogical: 6f);
                return;
            }

            var diffText = BuildCoreDiffText(core);
            var actionLabel = GetCoreOnlyActionLabel(core.State);
            if (actionLabel is null)
            {
                LoaderTheme.DrawMutedWrapped(diffText);
                return;
            }

            var actionW = ImGui.CalcTextSize(actionLabel).X + ImGui.GetStyle().FramePadding.X * 2f;
            using var table = ImRaii.Table("##CoreDiffRow", 2, ImGuiTableFlags.SizingStretchProp);
            if (!table)
                return;

            ImGui.TableSetupColumn("##CoreDiffText", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("##CoreDiffAction", ImGuiTableColumnFlags.WidthFixed, actionW);
            ImGui.TableNextRow();

            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            LoaderTheme.DrawMutedWrapped(diffText);

            ImGui.TableNextColumn();
            var coreBlocked = snapshot.Loader?.RequiresReloadForSelectedCore == true;
            using (LoaderDisabledScope.Begin(busy || coreBlocked))
            {
                if (LoaderTheme.DrawSecondaryButton(actionLabel, new Vector2(actionW, 0f)))
                    _service.UpdateCoreOnly();
            }
        });
    }

    private void DrawVersionCombo(UpdateSnapshot snapshot, float width, bool busy)
    {
        var preview = FormatVersionLabel(snapshot, snapshot.SelectedVersion ?? string.Empty);
        ImGui.SetNextItemWidth(width);

        using (LoaderDisabledScope.Begin(busy || snapshot.Versions.Count == 0))
        using (var combo = ImRaii.Combo("##TargetVersion", preview))
        {
            if (!combo)
                return;

            foreach (var option in snapshot.Versions)
            {
                var selected = string.Equals(option.Version, snapshot.SelectedVersion, StringComparison.Ordinal);
                var label = FormatVersionOption(option);
                if (ImGui.Selectable(label, selected))
                    _service.SelectVersion(option.Version);

                if (selected)
                    ImGui.SetItemDefaultFocus();
            }
        }
    }

    private void DrawOptionalModulesSection(UpdateSnapshot snapshot, bool busy)
    {
        var scale = LoaderTheme.Scale;
        LoaderTheme.DrawMutedText(_loc.Get("updater.optionalTitle"));
        ImGui.Spacing();

        var reservedBottom = ComputeBottomAreaHeight(snapshot);
        var listHeight = MathF.Max(60f * scale, ImGui.GetContentRegionAvail().Y - reservedBottom);

        using (var child = ImRaii.Child(
            "##OptionalModulesList",
            new Vector2(-1f, listHeight),
            false,
            ImGuiWindowFlags.None))
        {
            if (!child)
                return;

            if (snapshot.IsLoadingManifest && snapshot.OptionalModules.Count == 0)
            {
                _theme.DrawCard("opt-loading", LoaderTheme.Border, LoaderTheme.SubtleBg, () =>
                {
                    LoaderTheme.DrawMutedText(_loc.Get("updater.loadingManifest"));
                });
                return;
            }

            if (snapshot.OptionalModules.Count == 0)
            {
                _theme.DrawCard("opt-empty", LoaderTheme.Border, LoaderTheme.SubtleBg, () =>
                {
                    LoaderTheme.DrawMutedText(_loc.Get("updater.optionalEmpty"));
                });
                return;
            }

            foreach (var module in snapshot.OptionalModules)
                DrawOptionalModuleCard(snapshot, module, busy);
        }
    }

    private void DrawOptionalModuleCard(UpdateSnapshot snapshot, UpdateOptionalModuleStatus module, bool busy)
    {
        var scale = LoaderTheme.Scale;
        var isRunningThis = string.Equals(snapshot.ActiveOperation?.TargetId, module.Id, StringComparison.OrdinalIgnoreCase);
        var borderColor = isRunningThis
            ? LoaderTheme.Accent with { W = 0.65f }
            : module.State is OptionalModuleState.UpdateAvailable or OptionalModuleState.NeedsRepair
                ? LoaderTheme.Accent with { W = 0.40f }
                : LoaderTheme.Border;

        _theme.DrawCard("opt-" + module.Id, borderColor, LoaderTheme.CardBg, () =>
        {
            using var idScope = ImRaii.PushId(module.Id);
            var availW = MathF.Max(1f, ImGui.GetContentRegionAvail().X);
            var padX = ImGui.GetStyle().FramePadding.X * 2f;
            var spacing = ImGui.GetStyle().ItemSpacing.X;

            var primaryLabel = GetOptionalPrimaryActionLabel(module.State);
            var showUninstall = module.State != OptionalModuleState.NotInstalled;
            var uninstallLabel = _loc.Get("updater.optional.uninstall");

            var primaryW = primaryLabel is not null ? ImGui.CalcTextSize(primaryLabel).X + padX : 0f;
            var uninstallW = showUninstall ? ImGui.CalcTextSize(uninstallLabel).X + padX : 0f;
            var buttonsTotalW = primaryW + uninstallW + (primaryLabel is not null && showUninstall ? spacing : 0f);

            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(_loc.Get(module.DisplayKey));

            ImGui.SameLine();
            var (badgeText, badgeColor) = GetOptionalBadge(module.State);
            LoaderTheme.DrawStatusPill(badgeText, badgeColor);

            if (module.State == OptionalModuleState.NotInstalled && module.DefaultSelected)
            {
                ImGui.SameLine();
                LoaderTheme.DrawStatusPill(_loc.Get("updater.state.recommended"), LoaderTheme.Info);
            }

            if (buttonsTotalW > 0f)
            {
                ImGui.SameLine(MathF.Max(1f, availW - buttonsTotalW));
                using (LoaderDisabledScope.Begin(busy || snapshot.IsLoadingManifest))
                {
                    if (primaryLabel is not null)
                    {
                        var clicked = module.State == OptionalModuleState.NotInstalled
                            ? LoaderTheme.DrawSecondaryButton(primaryLabel, new Vector2(primaryW, 0f))
                            : LoaderTheme.DrawPrimaryButton(primaryLabel, new Vector2(primaryW, 0f));
                        if (clicked)
                            _service.InstallOrUpdateOptionalModule(module.Id);

                        if (showUninstall)
                            ImGui.SameLine();
                    }

                    if (showUninstall && LoaderTheme.DrawDangerSubtleButton(uninstallLabel, new Vector2(uninstallW, 0f)))
                        _service.UninstallOptionalModule(module.Id);
                }
            }

            var descKey = module.DisplayKey + "Desc";
            var desc = _loc.Get(descKey);
            if (!string.Equals(desc, descKey, StringComparison.Ordinal))
                LoaderTheme.DrawMutedText(desc);

            var metaLine = BuildOptionalMetaText(module);
            LoaderTheme.DrawMutedText(metaLine);

            if (module.State is OptionalModuleState.UpdateAvailable or OptionalModuleState.NeedsRepair
                && module.PendingFiles > 0)
            {
                ImGui.SameLine();
                LoaderTheme.DrawMutedText("·");
                ImGui.SameLine();
                using var accentText = ImRaii.PushColor(ImGuiCol.Text, LoaderTheme.Info);
                ImGui.TextUnformatted(string.Format(
                    _loc.Get("updater.optional.diffHint"),
                    UpdateManifestParser.FormatSize(module.PendingDownloadBytes),
                    module.PendingFiles));
            }
        }, gapLogical: 8f);
    }

    private void DrawFeedbackBanner(UpdateSnapshot snapshot)
    {
        if (snapshot.ActiveOperation is { } op)
        {
            _theme.DrawCard("active-op", LoaderTheme.Accent with { W = 0.65f }, LoaderTheme.SubtleBg, () =>
            {
                var availW = MathF.Max(1f, ImGui.GetContentRegionAvail().X);
                var phaseText = FormatPhaseTitle(op);

                ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted(phaseText);

                if (op.Phase == UpdateOperationPhase.Downloading && op.TotalBytes > 0)
                {
                    var pct = string.Format(_loc.Get("updater.percent"), op.Progress * 100);
                    ImGui.SameLine(MathF.Max(1f, availW - ImGui.CalcTextSize(pct).X));
                    ImGui.TextUnformatted(pct);
                }

                var indeterminate = op.Phase is UpdateOperationPhase.Preparing
                    or UpdateOperationPhase.RollingBack
                    or UpdateOperationPhase.LoadingCore
                    || (op.Phase == UpdateOperationPhase.Downloading && op.TotalBytes <= 0)
                    || (op.Phase != UpdateOperationPhase.Downloading && op.TotalFiles <= 0);

                ImGui.Spacing();
                LoaderTheme.DrawProgressBar(op.Progress, indeterminate);
                ImGui.Spacing();

                var detailLeft = op.Phase == UpdateOperationPhase.Downloading
                    ? string.Format(
                        "{0} · {1}",
                        string.Format(_loc.Get("updater.files"), op.CompletedFiles, op.TotalFiles),
                        string.Format(
                            _loc.Get("updater.bytes"),
                            UpdateManifestParser.FormatSize(op.CompletedBytes),
                            UpdateManifestParser.FormatSize(op.TotalBytes)))
                    : op.TotalFiles > 0
                        ? string.Format(_loc.Get("updater.files"), op.CompletedFiles, op.TotalFiles)
                        : string.Empty;

                var metaText = detailLeft;
                if (!string.IsNullOrWhiteSpace(op.CurrentFile))
                {
                    var currentText = string.Format(_loc.Get("updater.current"), EllipsizePathStart(op.CurrentFile));
                    metaText = string.IsNullOrEmpty(metaText)
                        ? currentText
                        : $"{metaText} · {currentText}";
                }

                var cancelLabel = _loc.Get("updater.cancelOp");
                var cancelW = op.CanCancel
                    ? ImGui.CalcTextSize(cancelLabel).X + ImGui.GetStyle().FramePadding.X * 2f
                    : 0f;

                if (op.CanCancel)
                {
                    using var table = ImRaii.Table("##ActiveOpMeta", 2, ImGuiTableFlags.SizingStretchProp);
                    if (table)
                    {
                        ImGui.TableSetupColumn("##MetaText", ImGuiTableColumnFlags.WidthStretch);
                        ImGui.TableSetupColumn("##MetaCancel", ImGuiTableColumnFlags.WidthFixed, cancelW);
                        ImGui.TableNextRow();

                        ImGui.TableNextColumn();
                        if (!string.IsNullOrEmpty(metaText))
                        {
                            ImGui.AlignTextToFramePadding();
                            LoaderTheme.DrawMutedWrapped(metaText);
                        }

                        ImGui.TableNextColumn();
                        if (LoaderTheme.DrawSecondaryButton(cancelLabel, new Vector2(cancelW, 0f)))
                            _service.CancelCurrentOperation();
                    }
                }
                else if (!string.IsNullOrEmpty(metaText))
                {
                    LoaderTheme.DrawMutedWrapped(metaText);
                }
            }, gapLogical: 8f);
            return;
        }

        if (!string.IsNullOrWhiteSpace(snapshot.Error))
        {
            _theme.DrawCard("error-banner", LoaderTheme.Error with { W = 0.65f }, LoaderTheme.SubtleBg, () =>
            {
                var dismissLabel = _loc.Get("updater.dismiss");
                var dismissW = ImGui.CalcTextSize(dismissLabel).X + ImGui.GetStyle().FramePadding.X * 2f;

                using (var errColor = ImRaii.PushColor(ImGuiCol.Text, LoaderTheme.Error))
                    ImGui.TextWrapped(snapshot.Error);

                var logText = string.Format(_loc.Get("updater.log"), snapshot.LogPath);
                using var table = ImRaii.Table("##ErrorLogRow", 2, ImGuiTableFlags.SizingStretchProp);
                if (!table)
                    return;

                ImGui.TableSetupColumn("##ErrorLog", ImGuiTableColumnFlags.WidthStretch);
                ImGui.TableSetupColumn("##ErrorDismiss", ImGuiTableColumnFlags.WidthFixed, dismissW);
                ImGui.TableNextRow();

                ImGui.TableNextColumn();
                ImGui.AlignTextToFramePadding();
                LoaderTheme.DrawMutedWrapped(logText);

                ImGui.TableNextColumn();
                if (LoaderTheme.DrawSecondaryButton(dismissLabel, new Vector2(dismissW, 0f)))
                    _service.DismissNoticeOrError();
            }, gapLogical: 8f);
            return;
        }

        if (!string.IsNullOrWhiteSpace(snapshot.StatusNotice))
        {
            _theme.DrawCard("notice-banner", LoaderTheme.Success with { W = 0.55f }, LoaderTheme.SubtleBg, () =>
            {
                var dismissLabel = _loc.Get("updater.dismiss");
                var dismissW = ImGui.CalcTextSize(dismissLabel).X + ImGui.GetStyle().FramePadding.X * 2f;

                using var table = ImRaii.Table("##NoticeRow", 2, ImGuiTableFlags.SizingStretchProp);
                if (!table)
                    return;

                ImGui.TableSetupColumn("##NoticeText", ImGuiTableColumnFlags.WidthStretch);
                ImGui.TableSetupColumn("##NoticeDismiss", ImGuiTableColumnFlags.WidthFixed, dismissW);
                ImGui.TableNextRow();

                ImGui.TableNextColumn();
                ImGui.AlignTextToFramePadding();
                using (var okColor = ImRaii.PushColor(ImGuiCol.Text, LoaderTheme.Success))
                    ImGui.TextWrapped(snapshot.StatusNotice);

                ImGui.TableNextColumn();
                if (LoaderTheme.DrawSecondaryButton(dismissLabel, new Vector2(dismissW, 0f)))
                    _service.DismissNoticeOrError();
            }, gapLogical: 8f);
        }
    }

    private void DrawFooter(UpdateSnapshot snapshot, bool busy)
    {
        ImGui.Separator();
        ImGui.Spacing();

        var padX = ImGui.GetStyle().FramePadding.X * 2f;
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var availW = MathF.Max(1f, ImGui.GetContentRegionAvail().X);

        if (snapshot.HasBatchUpdates)
        {
            var batchLabel = _loc.Get("updater.updateAllInstalled");
            using (LoaderDisabledScope.Begin(busy || snapshot.IsLoadingManifest))
            {
                if (LoaderTheme.DrawSecondaryButton(batchLabel))
                    _service.UpdateAllInstalled();
            }
        }

        var core = snapshot.Core;
        var buttons = new List<(string Label, bool IsPrimary, bool Enabled, Action OnClick)>();

        if (core is null)
        {
            if (snapshot.CanContinueWithLocal)
            {
                var label = BuildLaunchLocalLabel(snapshot.ReleaseVersion);
                buttons.Add((label, true, !busy, _service.LaunchLocal));
            }
        }
        else if (core.State is CoreModuleState.UpToDate or CoreModuleState.PendingLaunch)
        {
            buttons.Add((_loc.Get("updater.core.launch"), true, !busy, _service.LaunchLocal));
        }
        else
        {
            if (snapshot.CanContinueWithLocal)
                buttons.Add((BuildLaunchLocalLabel(snapshot.ReleaseVersion), false, !busy, _service.LaunchLocal));

            var coreBlocked = snapshot.Loader?.RequiresReloadForSelectedCore == true;
            var primaryLabel = core.State switch
            {
                CoreModuleState.NotInstalled => _loc.Get("updater.core.installAndLaunch"),
                CoreModuleState.RollbackAvailable => _loc.Get("updater.core.switchAndLaunch"),
                CoreModuleState.NeedsRepair => _loc.Get("updater.core.repairAndLaunch"),
                _ => _loc.Get("updater.core.updateAndLaunch"),
            };
            buttons.Add((primaryLabel, true, !busy && !snapshot.IsLoadingManifest && !coreBlocked, _service.UpdateCoreAndLaunch));
        }

        if (buttons.Count == 0)
            return;

        float totalRightW = 0f;
        for (var i = 0; i < buttons.Count; i++)
        {
            totalRightW += ImGui.CalcTextSize(buttons[i].Label).X + padX;
            if (i > 0)
                totalRightW += spacing;
        }

        var cursorX = MathF.Max(ImGui.GetCursorPosX(), ImGui.GetWindowContentRegionMax().X - totalRightW);
        if (snapshot.HasBatchUpdates)
            ImGui.SameLine(cursorX);
        else
            ImGui.SetCursorPosX(cursorX);

        for (var i = 0; i < buttons.Count; i++)
        {
            var (label, isPrimary, enabled, onClick) = buttons[i];
            var width = ImGui.CalcTextSize(label).X + padX;
            using (LoaderDisabledScope.Begin(!enabled))
            {
                var clicked = isPrimary
                    ? LoaderTheme.DrawPrimaryButton(label, new Vector2(width, 0f))
                    : LoaderTheme.DrawSecondaryButton(label, new Vector2(width, 0f));
                if (clicked)
                    onClick();
            }

            if (i < buttons.Count - 1)
                ImGui.SameLine();
        }
    }

    private void DrawFailed(UpdateSnapshot snapshot)
    {
        DrawHeader(snapshot, allowRefresh: false);

        _theme.DrawCard("failed", LoaderTheme.Error with { W = 0.65f }, LoaderTheme.CardBg, () =>
        {
            using (var errColor = ImRaii.PushColor(ImGuiCol.Text, LoaderTheme.Error))
                ImGui.TextWrapped(_loc.Get("updater.failed"));

            if (!string.IsNullOrWhiteSpace(snapshot.Error))
            {
                ImGui.Spacing();
                ImGui.TextWrapped(snapshot.Error);
            }

            ImGui.Spacing();
            LoaderTheme.DrawMutedWrapped(string.Format(_loc.Get("updater.log"), snapshot.LogPath));
            ImGui.Spacing();

            if (snapshot.CanRetry && LoaderTheme.DrawPrimaryButton(_loc.Get("updater.retry")))
                _service.Retry();

            if (snapshot.CanContinueWithLocal)
            {
                if (snapshot.CanRetry)
                    ImGui.SameLine();
                if (LoaderTheme.DrawSecondaryButton(_loc.Get("updater.continue")))
                    _service.LaunchLocal();
            }
        });
    }

    private float ComputeBottomAreaHeight(UpdateSnapshot snapshot)
    {
        var scale = LoaderTheme.Scale;
        var footerH = 44f * scale;
        if (snapshot.ActiveOperation is not null)
            return footerH + 108f * scale;
        if (!string.IsNullOrWhiteSpace(snapshot.Error))
            return footerH + 102f * scale;
        if (!string.IsNullOrWhiteSpace(snapshot.StatusNotice))
            return footerH + 62f * scale;
        return footerH;
    }

    private string FormatVersionLabel(UpdateSnapshot snapshot, string version)
    {
        if (string.IsNullOrWhiteSpace(version))
            return string.Empty;

        foreach (var option in snapshot.Versions)
        {
            if (string.Equals(option.Version, version, StringComparison.Ordinal))
                return FormatVersionOption(option);
        }

        return version;
    }

    private string FormatVersionOption(UpdateVersionOption option)
    {
        var tags = new List<string>(2);
        if (option.IsLatest)
            tags.Add(_loc.Get("updater.latestTag"));
        if (option.IsInstalled)
            tags.Add(_loc.Get("updater.installedTag"));

        return tags.Count > 0
            ? $"v{option.Version} ({string.Join(" · ", tags)})"
            : $"v{option.Version}";
    }

    private (string Text, Vector4 Color) GetCoreBadge(CoreModuleState state) => state switch
    {
        CoreModuleState.UpToDate => (_loc.Get("updater.state.upToDate"), LoaderTheme.Success),
        CoreModuleState.PendingLaunch => (_loc.Get("updater.state.pendingLaunch"), LoaderTheme.Success),
        CoreModuleState.UpdateAvailable => (_loc.Get("updater.state.updateAvailable"), LoaderTheme.Accent),
        CoreModuleState.RollbackAvailable => (_loc.Get("updater.state.rollbackAvailable"), LoaderTheme.Warning),
        CoreModuleState.NeedsRepair => (_loc.Get("updater.state.needsRepair"), LoaderTheme.Warning),
        _ => (_loc.Get("updater.state.notInstalled"), LoaderTheme.Warning),
    };

    private string BuildCoreDiffText(UpdateCoreStatus core)
    {
        var totalSize = UpdateManifestParser.FormatSize(core.TotalBytes);
        if (core.State == CoreModuleState.PendingLaunch)
            return string.Format(_loc.Get("updater.core.diffPending"), core.TotalFiles, totalSize);

        if (core.PendingFiles == 0 && core.PendingDeleteFiles == 0)
            return string.Format(_loc.Get("updater.core.diffClean"), core.TotalFiles, totalSize);

        if (core.PendingFiles == 0 && core.PendingDeleteFiles > 0)
            return string.Format(_loc.Get("updater.core.diffDeleteOnly"), core.TotalFiles, totalSize, core.PendingDeleteFiles);

        return string.Format(
            _loc.Get("updater.core.diffDownload"),
            core.TotalFiles,
            totalSize,
            UpdateManifestParser.FormatSize(core.PendingDownloadBytes),
            core.PendingFiles);
    }

    private string? GetCoreOnlyActionLabel(CoreModuleState state) => state switch
    {
        CoreModuleState.NotInstalled => _loc.Get("updater.core.actionInstall"),
        CoreModuleState.UpdateAvailable => _loc.Get("updater.core.actionUpdate"),
        CoreModuleState.RollbackAvailable => _loc.Get("updater.core.actionSwitch"),
        CoreModuleState.NeedsRepair => _loc.Get("updater.core.actionRepair"),
        _ => null,
    };

    private (string Text, Vector4 Color) GetOptionalBadge(OptionalModuleState state) => state switch
    {
        OptionalModuleState.UpToDate => (_loc.Get("updater.state.upToDate"), LoaderTheme.Success),
        OptionalModuleState.UpdateAvailable => (_loc.Get("updater.state.updateAvailable"), LoaderTheme.Accent),
        OptionalModuleState.NeedsRepair => (_loc.Get("updater.state.needsRepair"), LoaderTheme.Warning),
        _ => (_loc.Get("updater.state.notInstalled"), LoaderTheme.Neutral),
    };

    private string? GetOptionalPrimaryActionLabel(OptionalModuleState state) => state switch
    {
        OptionalModuleState.NotInstalled => _loc.Get("updater.optional.install"),
        OptionalModuleState.UpdateAvailable => _loc.Get("updater.optional.update"),
        OptionalModuleState.NeedsRepair => _loc.Get("updater.optional.repair"),
        _ => null,
    };

    private string BuildOptionalMetaText(UpdateOptionalModuleStatus module)
    {
        var size = UpdateManifestParser.FormatSize(module.TotalBytes);
        if (module.State == OptionalModuleState.NotInstalled)
        {
            return !string.IsNullOrWhiteSpace(module.TargetVersion)
                ? string.Format(_loc.Get("updater.optional.metaNotInstalledVersioned"), module.TargetVersion, size, module.TotalFiles)
                : string.Format(_loc.Get("updater.optional.metaNotInstalled"), size, module.TotalFiles);
        }

        if (module.State == OptionalModuleState.UpdateAvailable
            && !string.IsNullOrWhiteSpace(module.InstalledVersion)
            && !string.IsNullOrWhiteSpace(module.TargetVersion)
            && !string.Equals(module.InstalledVersion, module.TargetVersion, StringComparison.Ordinal))
        {
            return string.Format(
                _loc.Get("updater.optional.metaInstalledUpdate"),
                module.InstalledVersion,
                module.TargetVersion,
                size,
                module.TotalFiles);
        }

        return !string.IsNullOrWhiteSpace(module.InstalledVersion)
            ? string.Format(_loc.Get("updater.optional.metaInstalled"), module.InstalledVersion, size, module.TotalFiles)
            : string.Format(_loc.Get("updater.optional.metaInstalledUnknown"), size, module.TotalFiles);
    }

    private string FormatPhaseTitle(UpdateActiveOperation op) => op.Phase switch
    {
        UpdateOperationPhase.Preparing => string.Format(_loc.Get("updater.phase.preparing"), op.TargetDisplayName),
        UpdateOperationPhase.BackingUp => string.Format(_loc.Get("updater.phase.backingUp"), op.TargetDisplayName),
        UpdateOperationPhase.Downloading => string.Format(_loc.Get("updater.phase.downloading"), op.TargetDisplayName),
        UpdateOperationPhase.Applying => string.Format(_loc.Get("updater.phase.applying"), op.TargetDisplayName),
        UpdateOperationPhase.Cleaning => string.Format(_loc.Get("updater.phase.cleaning"), op.TargetDisplayName),
        UpdateOperationPhase.RollingBack => _loc.Get("updater.phase.rollingBack"),
        UpdateOperationPhase.LoadingCore => _loc.Get("updater.phase.loadingCore"),
        _ => op.TargetDisplayName,
    };

    internal static string EllipsizePathStart(string path, int maxChars = 48)
    {
        if (string.IsNullOrEmpty(path) || maxChars <= 0 || path.Length <= maxChars)
            return path;

        return maxChars <= 3
            ? path[^maxChars..]
            : "..." + path[^(maxChars - 3)..];
    }

    private string BuildLaunchLocalLabel(string? installedVersion) =>
        !string.IsNullOrWhiteSpace(installedVersion)
            ? string.Format(_loc.Get("updater.core.launchLocal"), installedVersion)
            : _loc.Get("updater.core.launchLocalUnknown");
}
