using System.Globalization;
using AEAssist4.Config;
using AEAssist4.Framework.Modules;
using AEAssist4.ImGuiEx.Controls;
using AEAssist4.ImGuiEx.Layout;
using AEAssist4.ImGuiEx.Primitives;
using AEAssist4.ImGuiEx.Safety;
using AEAssist4.Trust.EncounterSdk;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin;

namespace AEAssist4.Trust;

/// <summary>
/// 主窗口「亲信战友」浮岛管理页：
/// 分 4 个页签卡片呈现刷本与进本、副本清单与旧配置迁移、混合求解与高难协同、战术雷达与 3D 指引；
/// 严格遵循浮岛规范（无手写成对 ImGui、零中文字面量、零硬编码颜色、缓存绘制委托避免热路径分配）。
/// </summary>
internal sealed class TrustModule : IModule
{
    private const float ControlWidth = 220f;
    private const float PathInputWidth = 340f;

    private readonly Configuration _configuration;
    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly TrustCombatCoordinator _coordinator;
    private readonly TrustFrameUpdater _frameUpdater;
    private readonly BuiltInDungeonCatalog _catalog;
    private readonly DutyCycleOrchestrator _dutyCycle;
    private readonly DungeonFlowEngine _flowEngine;
    private readonly MovementArbiter _movementArbiter;
    private readonly LegacyTrustConfigMigrator _legacyMigrator;
    private readonly StrategyProfileCatalog _strategyCatalog;
    private readonly TrustPackLoader? _packLoader;
    private readonly TrustEncounterHost? _encounterHost;

    private readonly string[] _tabLabels = new string[4];
    private readonly Action _drawRunControl;
    private readonly Action _drawRunPrep;
    private readonly Action _drawRunLevelBands;
    private readonly Action _drawManifestsList;
    private readonly Action _drawLegacyMigration;
    private readonly Action _drawSolverStatus;
    private readonly Action _drawEncounterStrategy;
    private readonly Action _drawSolverParams;
    private readonly Action _drawRadarConfig;
    private readonly Action _drawRadar3D;
    private readonly Action _drawEntryModeOptions;
    private readonly Action _drawRosterStrategyOptions;
    private readonly Action _drawRepairModeOptions;
    private readonly Action _drawLootRuleOptions;
    private readonly Action _drawRadarOrientationOptions;
    private readonly Action _drawStrategyProfileOptions;
    private readonly Action _drawEncounterPresetOptions;
    private readonly Action _drawEncounterOptionValues;

    private readonly Card _runControlCard;
    private readonly Card _runPrepCard;
    private readonly Card _runLevelBandsCard;
    private readonly Card _manifestsListCard;
    private readonly Card _legacyMigrationCard;
    private readonly Card _solverStatusCard;
    private readonly Card _encounterStrategyCard;
    private readonly Card _solverParamsCard;
    private readonly Card _radarConfigCard;
    private readonly Card _radar3DCard;

    private IReadOnlyList<DungeonManifest> _cachedManifests = [];
    private int _stepJumpInput;
    private int _drawingEncounterOptionIndex = -1;
    private string _customDirInput = string.Empty;
    private string _legacyFilePathInput = string.Empty;
    private int _lastReloadedCount = -1;
    private LegacyMigrationResult? _lastMigrationResult;
    private string _lastMigrationError = string.Empty;
    private bool _lastMigrationRegistered;
    private bool _changed;

    /// <summary>构造亲信战友浮岛管理页模块。</summary>
    public TrustModule(
        Configuration configuration,
        IDalamudPluginInterface pluginInterface,
        TrustCombatCoordinator coordinator,
        TrustFrameUpdater frameUpdater,
        BuiltInDungeonCatalog catalog,
        DutyCycleOrchestrator dutyCycle,
        DungeonFlowEngine flowEngine,
        MovementArbiter movementArbiter,
        LegacyTrustConfigMigrator legacyMigrator,
        StrategyProfileCatalog strategyCatalog,
        TrustPackLoader? packLoader = null,
        TrustEncounterHost? encounterHost = null)
    {
        _configuration = configuration;
        _pluginInterface = pluginInterface;
        _coordinator = coordinator;
        _frameUpdater = frameUpdater;
        _catalog = catalog;
        _dutyCycle = dutyCycle;
        _flowEngine = flowEngine;
        _movementArbiter = movementArbiter;
        _legacyMigrator = legacyMigrator;
        _strategyCatalog = strategyCatalog;
        _packLoader = packLoader;
        _encounterHost = encounterHost;

        _customDirInput = _configuration.Trust.CustomManifestDirectory;
        _cachedManifests = _catalog.GetAllManifests();

        _drawRunControl = DrawRunControlContent;
        _drawRunPrep = DrawRunPrepContent;
        _drawRunLevelBands = DrawRunLevelBandsContent;
        _drawManifestsList = DrawManifestsListContent;
        _drawLegacyMigration = DrawLegacyMigrationContent;
        _drawSolverStatus = DrawSolverStatusContent;
        _drawEncounterStrategy = DrawEncounterStrategyContent;
        _drawSolverParams = DrawSolverParamsContent;
        _drawRadarConfig = DrawRadarConfigContent;
        _drawRadar3D = DrawRadar3DContent;
        _drawEntryModeOptions = DrawEntryModeOptions;
        _drawRosterStrategyOptions = DrawRosterStrategyOptions;
        _drawRepairModeOptions = DrawRepairModeOptions;
        _drawLootRuleOptions = DrawLootRuleOptions;
        _drawRadarOrientationOptions = DrawRadarOrientationOptions;
        _drawStrategyProfileOptions = DrawStrategyProfileOptions;
        _drawEncounterPresetOptions = DrawEncounterPresetOptions;
        _drawEncounterOptionValues = DrawEncounterOptionValues;

        _runControlCard = new Card { Id = "trust-run-control", ContentsAction = _drawRunControl };
        _runPrepCard = new Card { Id = "trust-run-prep", ContentsAction = _drawRunPrep };
        _runLevelBandsCard = new Card { Id = "trust-run-level-bands", ContentsAction = _drawRunLevelBands };
        _manifestsListCard = new Card { Id = "trust-manifests-list", ContentsAction = _drawManifestsList };
        _legacyMigrationCard = new Card { Id = "trust-legacy-migration", ContentsAction = _drawLegacyMigration };
        _solverStatusCard = new Card { Id = "trust-solver-status", ContentsAction = _drawSolverStatus };
        _encounterStrategyCard = new Card { Id = "trust-encounter-strategy", ContentsAction = _drawEncounterStrategy };
        _solverParamsCard = new Card { Id = "trust-solver-params", ContentsAction = _drawSolverParams };
        _radarConfigCard = new Card { Id = "trust-radar-config", ContentsAction = _drawRadarConfig };
        _radar3DCard = new Card { Id = "trust-radar-3d", ContentsAction = _drawRadar3D };
    }

    /// <inheritdoc />
    public ModuleInfo Info { get; } = new("trust", "module.trust", ModuleOrder.Trust); // 亲信战友

    /// <inheritdoc />
    public void OnSelected()
    {
        _customDirInput = _configuration.Trust.CustomManifestDirectory;
        _cachedManifests = _catalog.GetAllManifests();
    }

    /// <inheritdoc />
    public void OnDeselected() { }

    /// <inheritdoc />
    public void DrawContent()
    {
        _changed = false;

        UiSectionHeader.Draw(App.Loc("module.trust")); // 亲信战友
        using (UiColors.Push(ImGuiCol.Text, UiColors.TextMuted()))
            UiText.Wrapped(App.Loc("trust.subtitle")); // 自动刷本、副本拓扑导航、混合避险求解与 2D 战术雷达。
        UiLayout.Spacer();

        _tabLabels[0] = App.Loc("trust.tab_run"); // 刷本与进本
        _tabLabels[1] = App.Loc("trust.tab_manifests"); // 清单与迁移
        _tabLabels[2] = App.Loc("trust.tab_solver"); // 求解与协同
        _tabLabels[3] = App.Loc("trust.tab_radar"); // 雷达与指引

        var activeTab = SegmentedTabs.Draw("##trust-tabs", _tabLabels);
        using var page = UiLayout.PageEnter("##trust-page", activeTab);
        UiLayout.Spacer();

        switch (activeTab)
        {
            case 0:
                _runControlCard.Draw();
                _runPrepCard.Draw();
                _runLevelBandsCard.Draw();
                break;
            case 1:
                _manifestsListCard.Draw();
                _legacyMigrationCard.Draw();
                break;
            case 2:
                _solverStatusCard.Draw();
                _encounterStrategyCard.Draw();
                _solverParamsCard.Draw();
                break;
            default:
                _radarConfigCard.Draw();
                _radar3DCard.Draw();
                break;
        }

        if (_changed)
        {
            _configuration.Trust.Normalize();
            _configuration.Save(_pluginInterface);
        }
    }

    // ════════════════════════════════════════════════════════════
    //  页签 0：刷本与进本
    // ════════════════════════════════════════════════════════════

    private void DrawRunControlContent()
    {
        var trust = _configuration.Trust;
        var plan = trust.GetActiveRunPlan();
        var accent = UiColors.Accent();

        UiText.Label(App.Loc("trust.run_control_card")); // 刷本与进本控制
        UiLayout.SameLine();
        DrawCycleStateBadge(_dutyCycle.State, trust.Enabled);
        UiLayout.Divider();

        if (IslandSwitch.Draw("##trust-master-switch", App.Loc("trust.enabled"), trust.Enabled, accent)) // 启用亲信战友与自动避险
        {
            if (trust.Enabled)
                _frameUpdater.StopCycle();
            else
                _frameUpdater.StartCycle();
            _changed = true;
        }
        UiTooltip.ForLast(App.Loc("trust.enabled_hint")); // 开启后驱动副本自动进本、走廊寻路、混合机制避险与自动开箱。
        UiLayout.SameLine();
        UiText.Label(App.Loc("trust.enabled")); // 启用亲信战友与自动避险

        UiLayout.Spacer();

        using (UiLayout.WithItemWidth(ControlWidth))
        {
            UiSelect.Combo(
                App.Loc("trust.entry_mode"), // 副本入口模式
                LocalizeEntryMode(plan.EntryMode),
                _drawEntryModeOptions);
        }
        UiTooltip.ForLast(App.Loc("trust.entry_mode_hint")); // 入口模式与具体副本清单解耦，可按需要切换亲信战友、剧情辅助器或任务搜索器。

        if (plan.EntryMode == DutyEntryMode.Trust)
        {
            using (UiLayout.WithItemWidth(ControlWidth))
            {
                UiSelect.Combo(
                    App.Loc("trust.roster_strategy"), // 亲信编队策略
                    LocalizeRosterStrategy(plan.RosterStrategy),
                    _drawRosterStrategyOptions);
            }
            UiTooltip.ForLast(App.Loc("trust.roster_strategy_hint")); // 亲信战友模式下的自动挑人策略。
        }

        var targetRuns = plan.TargetRunCount;
        using (UiLayout.WithItemWidth(ControlWidth))
        {
            if (UiInput.SliderInt(App.Loc("trust.target_runs"), ref targetRuns, 0, 50)) // 目标刷本次数
            {
                plan.TargetRunCount = Math.Max(0, targetRuns);
                _changed = true;
            }
        }
        UiTooltip.ForLast(App.Loc("trust.target_runs_hint")); // 设为 0 表示持续循环，直至手动关闭。

        MetricGrid.MetricRow(
            App.Loc("trust.completed_runs"), // 已完成次数
            plan.TargetRunCount > 0
                ? string.Create(CultureInfo.InvariantCulture, $"{_dutyCycle.CompletedRuns} / {plan.TargetRunCount}")
                : _dutyCycle.CompletedRuns.ToString(CultureInfo.InvariantCulture));

        if (plan.EntryMode == DutyEntryMode.DutyFinder)
        {
            UiLayout.Spacer();
            var unrestricted = plan.UnrestrictedParty;
            if (ConfigCheckbox.Draw(App.Loc("trust.df_unrestricted"), ref unrestricted)) // 解除人数限制
            {
                plan.UnrestrictedParty = unrestricted;
                _changed = true;
            }

            var levelSync = plan.LevelSync;
            if (ConfigCheckbox.Draw(App.Loc("trust.df_level_sync"), ref levelSync)) // 同步等级
            {
                plan.LevelSync = levelSync;
                _changed = true;
            }

            var minIlvl = plan.MinimalItemLevel;
            if (ConfigCheckbox.Draw(App.Loc("trust.df_min_ilvl"), ref minIlvl)) // 最低装等同步
            {
                plan.MinimalItemLevel = minIlvl;
                _changed = true;
            }

            var silenceEcho = plan.SilenceEcho;
            if (ConfigCheckbox.Draw(App.Loc("trust.df_silence_echo"), ref silenceEcho)) // 关闭超越之力
            {
                plan.SilenceEcho = silenceEcho;
                _changed = true;
            }
        }
    }

    private void DrawRunPrepContent()
    {
        var plan = _configuration.Trust.GetActiveRunPlan();

        UiText.Label(App.Loc("trust.prep_card")); // 战备与副本自动化
        UiLayout.Divider();

        var autoEquip = plan.AutoEquipRecommendedGear;
        if (ConfigCheckbox.Draw(App.Loc("trust.auto_equip"), ref autoEquip)) // 自动最强装备
        {
            plan.AutoEquipRecommendedGear = autoEquip;
            _changed = true;
        }
        UiTooltip.ForLast(App.Loc("trust.auto_equip_hint")); // 进本前自动装备当前职业推荐的最强装备。

        using (UiLayout.WithItemWidth(ControlWidth))
        {
            UiSelect.Combo(
                App.Loc("trust.repair_mode"), // 装备修理策略
                LocalizeRepairMode(plan.RepairMode),
                _drawRepairModeOptions);
        }

        if (plan.RepairMode != TrustRepairMode.Disabled)
        {
            var repairPct = plan.RepairThresholdPercent;
            using (UiLayout.Indent())
            using (UiLayout.WithItemWidth(ControlWidth))
            {
                if (UiInput.SliderInt(App.Loc("trust.repair_threshold"), ref repairPct, 1, 99)) // 修理耐久阈值
                {
                    plan.RepairThresholdPercent = Math.Clamp(repairPct, 1, 99);
                    _changed = true;
                }
            }
        }

        var extractMateria = plan.AutoExtractMateria;
        if (ConfigCheckbox.Draw(App.Loc("trust.auto_extract_materia"), ref extractMateria)) // 自动精炼魔晶石
        {
            plan.AutoExtractMateria = extractMateria;
            _changed = true;
        }

        using (UiLayout.WithItemWidth(ControlWidth))
        {
            UiSelect.Combo(
                App.Loc("trust.loot_rule"), // 战利品掷骰策略
                LocalizeLootRule(plan.LootRule),
                _drawLootRuleOptions);
        }

        var openChests = plan.OpenChests;
        if (ConfigCheckbox.Draw(App.Loc("trust.open_chests"), ref openChests)) // 脱战地面开箱
        {
            plan.OpenChests = openChests;
            _changed = true;
        }
        UiTooltip.ForLast(App.Loc("trust.open_chests_hint")); // 脱战时沿地面走过去开启附近宝箱，全程不使用瞬移。

        var skipCutscene = plan.AutoSkipCutscene;
        if (ConfigCheckbox.Draw(App.Loc("trust.skip_cutscene"), ref skipCutscene)) // 自动跳过过场动画
        {
            plan.AutoSkipCutscene = skipCutscene;
            _changed = true;
        }

        var foodId = unchecked((int)plan.FoodItemId);
        using (UiLayout.WithItemWidth(ControlWidth))
        {
            if (UiInput.DragInt(App.Loc("trust.food_item_id"), ref foodId, 1f, 0, 100000)) // 自动吃食物物品 ID
            {
                plan.FoodItemId = foodId > 0 ? (uint)foodId : 0u;
                _changed = true;
            }
        }
        UiTooltip.ForLast(App.Loc("trust.food_item_id_hint")); // 填 0 关闭自动食物；非 0 时在战前和 Boss 前按剩余时间自动补吃。

        if (plan.FoodItemId != 0)
        {
            var foodHq = plan.FoodHighQuality;
            using (UiLayout.Indent())
            {
                if (ConfigCheckbox.Draw(App.Loc("trust.food_hq"), ref foodHq)) // 优先使用 HQ 食物
                {
                    plan.FoodHighQuality = foodHq;
                    _changed = true;
                }
            }
        }

        var stuckTimeout = plan.StuckAbortTimeoutSec;
        using (UiLayout.WithItemWidth(ControlWidth))
        {
            if (UiInput.SliderFloat(App.Loc("trust.stuck_abort_sec"), ref stuckTimeout, 30f, 600f, "%.0f s")) // 防卡死退本超时
            {
                plan.StuckAbortTimeoutSec = Math.Clamp(stuckTimeout, 30f, 600f);
                _changed = true;
            }
        }
        UiTooltip.ForLast(App.Loc("trust.stuck_abort_sec_hint")); // 微偏和重算均无法脱困且超过此时间后，优雅退本并重新排本。
    }

    private void DrawRunLevelBandsContent()
    {
        var plan = _configuration.Trust.GetActiveRunPlan();
        UiText.Label(App.Loc("trust.level_bands_card")); // 等级段自动切本
        UiLayout.Divider();

        if (plan.LevelBandRules.Count == 0)
        {
            using (UiColors.Push(ImGuiCol.Text, UiColors.TextMuted()))
                UiText.Wrapped(App.Loc("trust.level_bands_empty")); // 当前未配置等级段切本规则，将按目录自动匹配适合等级的副本。
            if (ScaledButton.Draw(App.Loc("trust.restore_default_bands"), 160f)) // 恢复默认等级段
            {
                var defaults = TrustSettings.CreateDefaultRunPlan();
                plan.LevelBandRules.Clear();
                plan.LevelBandRules.AddRange(defaults.LevelBandRules);
                _changed = true;
            }
            return;
        }

        for (var i = 0; i < plan.LevelBandRules.Count; i++)
        {
            var rule = plan.LevelBandRules[i];
            var keyText = string.IsNullOrWhiteSpace(rule.DutyKey) ? "-" : rule.DutyKey;
            MetricGrid.MetricRow(
                string.Create(CultureInfo.InvariantCulture, $"Lv.{rule.MinLevel}-{rule.MaxLevel}"),
                string.Create(CultureInfo.InvariantCulture, $"{keyText} (#{rule.TerritoryId})"));
        }
    }

    // ════════════════════════════════════════════════════════════
    //  页签 1：副本清单与旧配置迁移
    // ════════════════════════════════════════════════════════════

    private void DrawManifestsListContent()
    {
        UiText.Label(App.Loc("trust.manifests_card")); // 副本拓扑清单与游标
        UiLayout.Divider();

        using (UiLayout.WithItemWidth(PathInputWidth))
        {
            if (UiInput.Text(App.Loc("trust.custom_manifest_dir"), ref _customDirInput, 260)) // 自定义清单目录
            {
                _configuration.Trust.CustomManifestDirectory = _customDirInput.Trim();
                _changed = true;
            }
        }
        UiTooltip.ForLast(App.Loc("trust.custom_manifest_dir_hint")); // 留空则使用插件默认配置目录下的 Trust/Manifests 文件夹。

        UiLayout.SameLine();
        if (ScaledButton.Draw(App.Loc("trust.reload_manifests"), 110f)) // 重新加载清单
        {
            _lastReloadedCount = _catalog.ReloadUserOverrides();
            _cachedManifests = _catalog.GetAllManifests();
        }

        if (_lastReloadedCount >= 0)
        {
            using (UiColors.Push(ImGuiCol.Text, UiColors.TextMuted()))
                UiText.Wrapped(App.Loc("trust.reload_manifests_summary", _cachedManifests.Count, _lastReloadedCount)); // 已加载 {0} 份清单（含 {1} 份用户覆盖）
        }

        UiLayout.Spacer();
        for (var i = 0; i < _cachedManifests.Count; i++)
        {
            var m = _cachedManifests[i];
            var modes = FormatSupportedModes(m);
            MetricGrid.MetricRow(
                string.Create(CultureInfo.InvariantCulture, $"#{m.TerritoryId} {m.DutyKey}"),
                App.Loc("trust.manifest_row_summary", m.MinLevel, m.MaxLevel, m.Checkpoints.Count, modes)); // Lv.{0}-{1} · {2} 步 · {3}
        }

        UiLayout.Divider();
        UiText.Label(App.Loc("trust.step_cursor_section")); // 运行时步进游标
        var totalSteps = _flowEngine.TotalSteps;
        var activeName = _flowEngine.ActiveManifest?.DutyKey ?? "-";
        MetricGrid.MetricRow(
            App.Loc("trust.active_manifest"), // 当前副本
            string.Create(CultureInfo.InvariantCulture, $"{activeName} ({_flowEngine.CurrentStepIndex} / {totalSteps})"));

        using (UiLayout.Disabled(totalSteps <= 0))
        {
            var maxIdx = Math.Max(0, totalSteps - 1);
            _stepJumpInput = Math.Clamp(_stepJumpInput, 0, maxIdx);
            using (UiLayout.WithItemWidth(ControlWidth))
            {
                UiInput.SliderInt(App.Loc("trust.step_jump_index"), ref _stepJumpInput, 0, maxIdx); // 目标检查点下标
            }
            UiLayout.SameLine();
            if (ScaledButton.Draw(App.Loc("trust.step_jump_btn"), 100f)) // 立即跳转
            {
                _flowEngine.NavigateToStep(_stepJumpInput);
            }
        }
    }

    private void DrawLegacyMigrationContent()
    {
        UiText.Label(App.Loc("trust.legacy_card")); // 旧版配置离线迁移
        UiLayout.Divider();

        using (UiColors.Push(ImGuiCol.Text, UiColors.TextMuted()))
            UiText.Wrapped(App.Loc("trust.legacy_desc")); // 仅提取旧版配置中的 Boss 场地与技能黑白名单，自动丢弃违规瞬移路点与内联脚本。
        UiLayout.Spacer();

        using (UiLayout.WithItemWidth(PathInputWidth))
        {
            UiInput.Text(App.Loc("trust.legacy_file_path"), ref _legacyFilePathInput, 512); // 旧版配置 JSON 路径
        }

        UiLayout.SameLine();
        if (ScaledButton.Draw(App.Loc("trust.legacy_migrate_btn"), 110f)) // 执行离线迁移
        {
            RunLegacyFileMigration();
        }

        if (!string.IsNullOrEmpty(_lastMigrationError))
        {
            UiLayout.Spacer();
            UiBanner.Error(_lastMigrationError);
        }

        if (_lastMigrationResult is { } migrated)
        {
            var report = migrated.Report;
            UiLayout.Spacer();
            MetricGrid.MetricRow(
                App.Loc("trust.legacy_territory"), // 目标区域 ID
                report.TerritoryId.ToString(CultureInfo.InvariantCulture));
            MetricGrid.MetricRow(
                App.Loc("trust.legacy_extracted_arenas"), // 提取 Boss 场地数
                report.ExtractedBossArenaCount.ToString(CultureInfo.InvariantCulture));
            MetricGrid.MetricRow(
                App.Loc("trust.legacy_extracted_lists"), // 提取白/黑/规避技能
                string.Create(CultureInfo.InvariantCulture, $"{report.ExtractedWhitelistCount} / {report.ExtractedBlacklistCount} / {report.ExtractedAvoidSpellCount}"));
            MetricGrid.MetricRow(
                App.Loc("trust.legacy_discarded_steps"), // 已丢弃旧瞬移路点
                report.DiscardedWaypointStepCount.ToString(CultureInfo.InvariantCulture),
                highlight: report.DiscardedWaypointStepCount > 0);
            MetricGrid.MetricRow(
                App.Loc("trust.legacy_discarded_unsafe"), // 已丢弃高空坐标 / 内联脚本
                string.Create(CultureInfo.InvariantCulture, $"{report.DiscardedHighAltitudeCoordCount} / {report.DiscardedInlineScriptCount}"),
                highlight: report.DiscardedHighAltitudeCoordCount > 0 || report.DiscardedInlineScriptCount > 0);

            UiLayout.Spacer();
            using (UiLayout.Disabled(migrated.Manifest.TerritoryId == 0))
            {
                if (ScaledButton.Draw(App.Loc("trust.legacy_apply_catalog"), 160f)) // 注册到当前目录
                {
                    _lastMigrationRegistered = _catalog.RegisterOverride(migrated.Manifest);
                    if (_lastMigrationRegistered)
                        _cachedManifests = _catalog.GetAllManifests();
                }
            }

            if (_lastMigrationRegistered)
            {
                UiLayout.SameLine();
                StatusBadge.Success(App.Loc("trust.legacy_applied_badge")); // 已注册
            }
        }
    }

    // ════════════════════════════════════════════════════════════
    //  页签 2：混合求解与高难协同
    // ════════════════════════════════════════════════════════════

    private void DrawSolverStatusContent()
    {
        var result = _coordinator.LastSolverResult;
        var mode = _coordinator.LastPartyMode;
        var owner = _movementArbiter.Owner;

        UiText.Label(App.Loc("trust.solver_status_card")); // 实时求解与运动主权
        UiLayout.SameLine();
        if (mode == PartyPlayMode.NpcTrustMode)
            StatusBadge.Info(App.Loc(TrustRadarLocKeys.ModeNpc)); // 亲信模式
        else
            StatusBadge.Warning(App.Loc(TrustRadarLocKeys.ModeParty)); // 真人协同
        UiLayout.Divider();

        MetricGrid.MetricRow(
            App.Loc("trust.metric_party_mode"), // 当前协同模式
            mode == PartyPlayMode.NpcTrustMode
                ? App.Loc(TrustRadarLocKeys.ModeNpc) // 亲信模式
                : App.Loc(TrustRadarLocKeys.ModeParty)); // 真人协同

        MetricGrid.MetricRow(
            App.Loc("trust.metric_solve_tier"), // 当前求解层级
            LocalizeSolveTier(result.Tier));

        MetricGrid.MetricRow(
            App.Loc("trust.metric_solve_time"), // 单帧求解耗时
            string.Create(CultureInfo.InvariantCulture, $"{result.ElapsedMicroseconds} us"));

        MetricGrid.MetricRow(
            App.Loc("trust.metric_hazards"), // 活跃危险（原始 / 裁决）
            string.Create(CultureInfo.InvariantCulture, $"{_coordinator.LastRawHazardCount} / {_coordinator.LastResolvedHazardCount}"));

        MetricGrid.MetricRow(
            App.Loc("trust.metric_movement_owner"), // 当前运动主权
            LocalizeMovementOwner(owner));

        MetricGrid.MetricRow(
            App.Loc("trust.metric_flow_state"), // 流程状态
            string.Create(CultureInfo.InvariantCulture, $"{_dutyCycle.State} / {_flowEngine.State}"));

        // v2 异步求解、延迟预算与冲刺遥测摘要。
        DrawV2TelemetryMetrics();

        // v3 剧本包与活跃机制模块摘要。
        if (_packLoader is not null)
        {
            MetricGrid.MetricRow(
                App.Loc("trust.metric_trust_packs"), // 剧本包索引
                string.Create(CultureInfo.InvariantCulture, $"{_packLoader.IndexedPackCount} / {_packLoader.IndexedEncounterCount} / {_packLoader.IndexedFlowCount}"));
        }

        if (_encounterHost is not null)
        {
            var encounterSummary = _encounterHost.IsModuleActive
                ? string.Create(CultureInfo.InvariantCulture, $"{_encounterHost.ActiveModuleKey} ({_encounterHost.ActivePhaseId ?? "-"})")
                : (_encounterHost.IsTripped
                    ? App.Loc("trust.encounter_tripped") // 已熔断回退
                    : App.Loc("trust.encounter_inactive")); // 未激活
            MetricGrid.MetricRow(
                App.Loc("trust.metric_active_encounter"), // 机制模块
                encounterSummary);
        }
    }

    private void DrawEncounterStrategyContent()
    {
        UiText.Label(App.Loc("trust.encounter_strategy_card")); // 当前副本攻略方案
        UiLayout.Divider();

        if (_encounterHost is not { IsModuleActive: true, ActiveModule: { } activeModule }
            || string.IsNullOrWhiteSpace(_encounterHost.ActiveModuleKey))
        {
            using (UiColors.Push(ImGuiCol.Text, UiColors.TextMuted()))
                UiText.Wrapped(App.Loc("trust.encounter_strategy_none_hint")); // 未进入支持独立攻略的副本，当前沿用全局攻略流派。
            return;
        }

        var moduleKey = _encounterHost.ActiveModuleKey!;
        var catalog = activeModule.StrategyCatalog;
        if (!catalog.HasStrategies)
        {
            using (UiColors.Push(ImGuiCol.Text, UiColors.TextMuted()))
                UiText.Wrapped(App.Loc("trust.encounter_strategy_default_desc", moduleKey)); // 当前副本（{0}）使用默认解法，无额外攻略预设。
            return;
        }

        var runtime = activeModule.ActiveStrategy;
        MetricGrid.MetricRow(
            App.Loc("trust.encounter_strategy_module"), // 当前副本模块
            moduleKey);

        if (catalog.Presets.Count > 0)
        {
            using (UiLayout.WithItemWidth(ControlWidth))
            {
                UiSelect.Combo(
                    $"{App.Loc("trust.encounter_strategy_preset")}##trust-encounter-preset", // 副本攻略预设
                    runtime.ActivePresetDisplayCode,
                    _drawEncounterPresetOptions);
            }
            UiTooltip.ForLast(App.Loc("trust.encounter_strategy_preset_hint")); // 为当前副本独立选择攻略预设，不影响其他副本配置。
        }

        if (catalog.Options.Count > 0)
        {
            UiLayout.Spacer();
            UiText.Label(App.Loc("trust.encounter_strategy_options")); // 机制选项覆写

            for (var i = 0; i < catalog.Options.Count; i++)
            {
                var opt = catalog.Options[i];
                var currentVal = runtime.GetOption(opt.OptionKey, opt.DefaultValue);
                var label = App.Loc(opt.DisplayKey); // 机制选项标签（由副本攻略声明）
                _drawingEncounterOptionIndex = i;
                using (UiLayout.WithItemWidth(ControlWidth))
                {
                    UiSelect.Combo(
                        string.Create(CultureInfo.InvariantCulture, $"{label}##trust-enc-opt-{i}"),
                        currentVal,
                        _drawEncounterOptionValues);
                }
            }

            _drawingEncounterOptionIndex = -1;
        }

        UiLayout.Spacer();
        if (ScaledButton.Draw(App.Loc("trust.encounter_strategy_reset"), 130f)) // 恢复默认攻略
        {
            _configuration.Trust.ResetEncounterStrategy(moduleKey);
            activeModule.ApplyStrategySelection(null);
            _coordinator.InvalidateAsyncEpoch();
            _changed = true;
        }
    }

    private void DrawSolverParamsContent()
    {
        var trust = _configuration.Trust;
        var coop = trust.Coop;
        var accent = UiColors.Accent();

        UiText.Label(App.Loc("trust.solver_params_card")); // 安全裕度与高难 SRD 阈值
        UiLayout.Divider();

        if (IslandSwitch.Draw("##trust-async-solver-switch", App.Loc("trust.async_solver_enabled"), trust.AsyncSolverEnabled, accent)) // 启用异步高精度求解
        {
            trust.AsyncSolverEnabled = !trust.AsyncSolverEnabled;
            _coordinator.InvalidateAsyncEpoch();
            _changed = true;
        }
        UiTooltip.ForLast(App.Loc("trust.async_solver_enabled_hint")); // 在独立后台线程求解多阶段路径，主线程仅运行亚毫秒实时护栏。
        UiLayout.SameLine();
        UiText.Label(App.Loc("trust.async_solver_enabled")); // 启用异步高精度求解

        using (UiLayout.WithItemWidth(ControlWidth))
        {
            UiSelect.Combo(
                $"{App.Loc("trust.strategy_profile")}##trust-strategy-profile", // 攻略流派
                LocalizeStrategyProfile(trust.ActiveStrategyProfileId),
                _drawStrategyProfileOptions);
        }
        UiTooltip.ForLast(App.Loc("trust.strategy_profile_hint")); // 切换 8 人优先级、旋转方向与换位规则，无需改动代码。

        var latencyCap = trust.NetworkLatencyCapMs;
        using (UiLayout.WithItemWidth(ControlWidth))
        {
            if (UiInput.SliderFloat(
                $"{App.Loc("trust.network_latency_cap_ms")}##trust-latency-cap", // 网络延迟冗余上限
                ref latencyCap,
                0f,
                LatencyBudgetModel.MaxNetworkRttMs,
                "%.0f ms"))
            {
                trust.NetworkLatencyCapMs = Math.Clamp(latencyCap, 0f, LatencyBudgetModel.MaxNetworkRttMs);
                _changed = true;
            }
        }
        UiTooltip.ForLast(App.Loc("trust.network_latency_cap_ms_hint")); // 网络往返预算硬封顶 150ms，用于紧致控制出圈与穿尾判定。

        if (IslandSwitch.Draw("##trust-auto-sprint-switch", App.Loc("trust.auto_sprint_enabled"), trust.AutoSprintEnabled, accent)) // 启用自动冲刺预约
        {
            trust.AutoSprintEnabled = !trust.AutoSprintEnabled;
            _changed = true;
        }
        UiTooltip.ForLast(App.Loc("trust.auto_sprint_enabled_hint")); // 仅在需要冲刺或安全收益高时以非阻塞方式预约冲刺，不卡断减伤与 GCD。
        UiLayout.SameLine();
        UiText.Label(App.Loc("trust.auto_sprint_enabled")); // 启用自动冲刺预约

        if (IslandSwitch.Draw("##trust-sprint-reservation-switch", App.Loc("trust.sprint_reservation_enabled"), trust.SprintReservationEnabled, accent)) // 启用 63s 时间轴冲刺预留
        {
            trust.SprintReservationEnabled = !trust.SprintReservationEnabled;
            _changed = true;
        }
        UiTooltip.ForLast(App.Loc("trust.sprint_reservation_enabled_hint")); // 未来 63 秒内存在必用冲刺机制时自动保留冷却，仅必死逃生可破锁。
        UiLayout.SameLine();
        UiText.Label(App.Loc("trust.sprint_reservation_enabled")); // 启用 63s 时间轴冲刺预留

        UiLayout.Divider();

        var forceHuman = coop.ForceHumanPartyMode;
        if (ConfigCheckbox.Draw(App.Loc("trust.force_human_mode"), ref forceHuman)) // 强制真人高难模式
        {
            coop.ForceHumanPartyMode = forceHuman;
            _changed = true;
        }
        UiTooltip.ForLast(App.Loc("trust.force_human_mode_hint")); // 开启后始终禁用 NPC 站位参考，全面启用队友协同 SRD 避险。

        var safetyMargin = coop.SafetyMarginYalms;
        using (UiLayout.WithItemWidth(ControlWidth))
        {
            if (UiInput.SliderFloat(App.Loc("trust.safety_margin"), ref safetyMargin, 0.10f, 1.50f, "%.2f y")) // 硬安全裕度
            {
                coop.SafetyMarginYalms = safetyMargin;
                _changed = true;
            }
        }
        UiTooltip.ForLast(App.Loc("trust.safety_margin_hint")); // 危险区外沿硬安全余量，默认 0.25y 兼顾窄缝通行与容错。

        var softMargin = coop.SoftMarginYalms;
        using (UiLayout.WithItemWidth(ControlWidth))
        {
            if (UiInput.SliderFloat(App.Loc("trust.soft_margin"), ref softMargin, coop.SafetyMarginYalms, 3.00f, "%.2f y")) // 贴边软安全裕度
            {
                coop.SoftMarginYalms = softMargin;
                _changed = true;
            }
        }

        var cushion = coop.SnapshotCushionSec;
        using (UiLayout.WithItemWidth(ControlWidth))
        {
            if (UiInput.SliderFloat(App.Loc("trust.snapshot_cushion"), ref cushion, 0.15f, 1.50f, "%.2f s")) // 快照延迟缓冲
            {
                coop.SnapshotCushionSec = cushion;
                _changed = true;
            }
        }

        var srdLead = coop.SrdAlertLeadSec;
        using (UiLayout.WithItemWidth(ControlWidth))
        {
            if (UiInput.SliderFloat(App.Loc("trust.srd_alert_lead"), ref srdLead, 0.20f, 3.00f, "%.2f s")) // SRD 预备滑步提前窗
            {
                coop.SrdAlertLeadSec = srdLead;
                _changed = true;
            }
        }
        UiTooltip.ForLast(App.Loc("trust.srd_alert_lead_hint")); // 队友机制临近最后撤离时刻前，提前进入预备滑步提示窗口的秒数。

        var srdHysteresis = coop.SrdHysteresisSec;
        using (UiLayout.WithItemWidth(ControlWidth))
        {
            if (UiInput.SliderFloat(App.Loc("trust.srd_hysteresis"), ref srdHysteresis, 0.10f, 2.00f, "%.2f s")) // 兜底撤离迟滞锁
            {
                coop.SrdHysteresisSec = srdHysteresis;
                _changed = true;
            }
        }

        var reverseMargin = coop.ReverseApproachExtraMarginSec;
        using (UiLayout.WithItemWidth(ControlWidth))
        {
            if (UiInput.SliderFloat(App.Loc("trust.reverse_margin"), ref reverseMargin, 0.00f, 1.50f, "%.2f s")) // 反向逼近额外提前量
            {
                coop.ReverseApproachExtraMarginSec = reverseMargin;
                _changed = true;
            }
        }

        var deadband = coop.ArrivalDeadbandYalms;
        using (UiLayout.WithItemWidth(ControlWidth))
        {
            if (UiInput.SliderFloat(
                App.Loc("trust.arrival_deadband"), // 落点到达死区
                ref deadband,
                MovementArbiter.MinArrivalDeadbandYalms,
                MovementArbiter.MaxArrivalDeadbandYalms,
                "%.2f y"))
            {
                coop.ArrivalDeadbandYalms = deadband;
                _changed = true;
            }
        }
    }

    // ════════════════════════════════════════════════════════════
    //  页签 3：战术雷达与 3D 指引
    // ════════════════════════════════════════════════════════════

    private void DrawRadarConfigContent()
    {
        var radar = _configuration.Trust.Radar;
        var accent = UiColors.Accent();

        UiText.Label(App.Loc("trust.radar_config_card")); // 2D 战术雷达浮窗
        UiLayout.Divider();

        if (IslandSwitch.Draw("##trust-radar-switch", App.Loc("trust.radar_enabled"), radar.Enabled, accent)) // 显示 2D 战术雷达浮窗
        {
            radar.Enabled = !radar.Enabled;
            _coordinator.SyncActiveSamplingSuppression();
            _changed = true;
        }
        UiTooltip.ForLast(App.Loc("trust.radar_enabled_hint")); // 独立 2D 战术雷达浮窗，分层展示地形墙体、时序危险、协同三态与规划路径。
        UiLayout.SameLine();
        UiText.Label(App.Loc("trust.radar_enabled")); // 显示 2D 战术雷达浮窗

        UiLayout.Spacer();

        using (UiLayout.WithItemWidth(ControlWidth))
        {
            UiSelect.Combo(
                App.Loc("trust.radar_orientation"), // 雷达朝向模式
                radar.Orientation == RadarOrientationMode.CameraUp
                    ? App.Loc(TrustRadarLocKeys.OrientationCamera) // 镜头朝上
                    : App.Loc(TrustRadarLocKeys.OrientationNorth), // 正北朝上
                _drawRadarOrientationOptions);
        }

        var zoom = radar.ZoomScale;
        using (UiLayout.WithItemWidth(ControlWidth))
        {
            if (UiInput.SliderFloat(App.Loc("trust.radar_zoom"), ref zoom, 0.50f, 3.00f, "%.2fx")) // 雷达缩放倍率
            {
                radar.ZoomScale = Math.Clamp(zoom, 0.5f, 3.0f);
                _changed = true;
            }
        }

        var showWalls = radar.ShowCorridorWalls;
        if (ConfigCheckbox.Draw(App.Loc("trust.radar_corridor_walls"), ref showWalls)) // 显示走廊墙体轮廓
        {
            radar.ShowCorridorWalls = showWalls;
            _changed = true;
        }

        var showAllies = radar.ShowAllyIntentVectors;
        if (ConfigCheckbox.Draw(App.Loc("trust.radar_ally_vectors"), ref showAllies)) // 显示队友协同状态
        {
            radar.ShowAllyIntentVectors = showAllies;
            _changed = true;
        }

        UiLayout.Divider();
        UiText.Label(App.Loc("trust.radar_telemetry_section")); // 实时引擎遥测
        DrawV2TelemetryMetrics();
    }

    private void DrawRadar3DContent()
    {
        var radar = _configuration.Trust.Radar;
        var accent = UiColors.Accent();

        UiText.Label(App.Loc("trust.radar_3d_card")); // 3D 贴地落点指引
        UiLayout.Divider();

        if (IslandSwitch.Draw("##trust-radar-3d-switch", App.Loc("trust.radar_3d_enabled"), radar.ShowWorld3DOverlay, accent)) // 启用 3D 贴地落点指引
        {
            radar.ShowWorld3DOverlay = !radar.ShowWorld3DOverlay;
            _changed = true;
        }
        UiTooltip.ForLast(App.Loc("trust.radar_3d_enabled_hint")); // 仅在地面绘制最终安全落点与紧急撤离指引线，保持视野简洁。
        UiLayout.SameLine();
        UiText.Label(App.Loc("trust.radar_3d_enabled")); // 启用 3D 贴地落点指引
    }

    // ════════════════════════════════════════════════════════════
    //  下拉选项回调（构造期缓存委托，零分配）
    // ════════════════════════════════════════════════════════════

    private void DrawEntryModeOptions()
    {
        var plan = _configuration.Trust.GetActiveRunPlan();
        DrawEnumSelectable(DutyEntryMode.Trust, plan.EntryMode, LocalizeEntryMode(DutyEntryMode.Trust), m => plan.EntryMode = m);
        DrawEnumSelectable(DutyEntryMode.DutySupport, plan.EntryMode, LocalizeEntryMode(DutyEntryMode.DutySupport), m => plan.EntryMode = m);
        DrawEnumSelectable(DutyEntryMode.DutyFinder, plan.EntryMode, LocalizeEntryMode(DutyEntryMode.DutyFinder), m => plan.EntryMode = m);
    }

    private void DrawRosterStrategyOptions()
    {
        var plan = _configuration.Trust.GetActiveRunPlan();
        DrawEnumSelectable(TrustRosterStrategy.BalancedLeveling, plan.RosterStrategy, LocalizeRosterStrategy(TrustRosterStrategy.BalancedLeveling), s => plan.RosterStrategy = s);
        DrawEnumSelectable(TrustRosterStrategy.LowestLevelFirst, plan.RosterStrategy, LocalizeRosterStrategy(TrustRosterStrategy.LowestLevelFirst), s => plan.RosterStrategy = s);
        DrawEnumSelectable(TrustRosterStrategy.FixedRoster, plan.RosterStrategy, LocalizeRosterStrategy(TrustRosterStrategy.FixedRoster), s => plan.RosterStrategy = s);
    }

    private void DrawRepairModeOptions()
    {
        var plan = _configuration.Trust.GetActiveRunPlan();
        DrawEnumSelectable(TrustRepairMode.Disabled, plan.RepairMode, LocalizeRepairMode(TrustRepairMode.Disabled), r => plan.RepairMode = r);
        DrawEnumSelectable(TrustRepairMode.SelfDarkMatter, plan.RepairMode, LocalizeRepairMode(TrustRepairMode.SelfDarkMatter), r => plan.RepairMode = r);
        DrawEnumSelectable(TrustRepairMode.NpcRepair, plan.RepairMode, LocalizeRepairMode(TrustRepairMode.NpcRepair), r => plan.RepairMode = r);
        DrawEnumSelectable(TrustRepairMode.SelfThenNpc, plan.RepairMode, LocalizeRepairMode(TrustRepairMode.SelfThenNpc), r => plan.RepairMode = r);
    }

    private void DrawLootRuleOptions()
    {
        var plan = _configuration.Trust.GetActiveRunPlan();
        DrawEnumSelectable(TrustLootRule.NeedThenGreed, plan.LootRule, LocalizeLootRule(TrustLootRule.NeedThenGreed), l => plan.LootRule = l);
        DrawEnumSelectable(TrustLootRule.GreedOnly, plan.LootRule, LocalizeLootRule(TrustLootRule.GreedOnly), l => plan.LootRule = l);
        DrawEnumSelectable(TrustLootRule.PassAll, plan.LootRule, LocalizeLootRule(TrustLootRule.PassAll), l => plan.LootRule = l);
        DrawEnumSelectable(TrustLootRule.Ignore, plan.LootRule, LocalizeLootRule(TrustLootRule.Ignore), l => plan.LootRule = l);
    }

    private void DrawRadarOrientationOptions()
    {
        var radar = _configuration.Trust.Radar;
        if (UiSelect.Selectable(App.Loc(TrustRadarLocKeys.OrientationNorth), radar.Orientation == RadarOrientationMode.NorthUp)) // 正北朝上
        {
            radar.Orientation = RadarOrientationMode.NorthUp;
            _changed = true;
        }
        if (UiSelect.Selectable(App.Loc(TrustRadarLocKeys.OrientationCamera), radar.Orientation == RadarOrientationMode.CameraUp)) // 镜头朝上
        {
            radar.Orientation = RadarOrientationMode.CameraUp;
            _changed = true;
        }
    }

    private void DrawStrategyProfileOptions()
    {
        var trust = _configuration.Trust;
        DrawStrategyProfileOption(TrustSettings.StrategyProfileGame8, StrategyPresetKind.Game8, trust);
        DrawStrategyProfileOption(TrustSettings.StrategyProfileMoogle, StrategyPresetKind.Moogle, trust);
        DrawStrategyProfileOption(TrustSettings.StrategyProfileWildUnified, StrategyPresetKind.WildUnified, trust);
        DrawStrategyProfileOption(TrustSettings.StrategyProfileNaPf, StrategyPresetKind.NaPf, trust);
    }

    private void DrawStrategyProfileOption(string profileId, StrategyPresetKind preset, TrustSettings trust)
    {
        var selected = string.Equals(trust.ActiveStrategyProfileId, profileId, StringComparison.OrdinalIgnoreCase);
        if (UiSelect.Selectable(LocalizeStrategyProfile(profileId), selected))
        {
            trust.ActiveStrategyProfileId = profileId;
            _strategyCatalog.SelectPreset(preset);
            _coordinator.InvalidateAsyncEpoch();
            _changed = true;
        }
    }

    private void DrawEncounterPresetOptions()
    {
        if (_encounterHost is not { IsModuleActive: true, ActiveModule: { } activeModule }
            || string.IsNullOrWhiteSpace(_encounterHost.ActiveModuleKey))
        {
            return;
        }

        var moduleKey = _encounterHost.ActiveModuleKey!;
        var presets = activeModule.StrategyCatalog.Presets;
        var activePresetId = activeModule.ActiveStrategy.ActivePresetId;
        for (var i = 0; i < presets.Count; i++)
        {
            var preset = presets[i];
            var selected = string.Equals(activePresetId, preset.PresetId, StringComparison.OrdinalIgnoreCase);
            if (UiSelect.Selectable(preset.DisplayCode, selected))
            {
                var selection = _configuration.Trust.GetOrCreateEncounterSelection(moduleKey);
                selection.PresetId = preset.PresetId;
                activeModule.ApplyStrategySelection(selection);
                _coordinator.InvalidateAsyncEpoch();
                _changed = true;
            }
        }
    }

    private void DrawEncounterOptionValues()
    {
        if (_encounterHost is not { IsModuleActive: true, ActiveModule: { } activeModule }
            || string.IsNullOrWhiteSpace(_encounterHost.ActiveModuleKey))
        {
            return;
        }

        var options = activeModule.StrategyCatalog.Options;
        if ((uint)_drawingEncounterOptionIndex >= (uint)options.Count)
            return;

        var moduleKey = _encounterHost.ActiveModuleKey!;
        var opt = options[_drawingEncounterOptionIndex];
        var currentVal = activeModule.ActiveStrategy.GetOption(opt.OptionKey, opt.DefaultValue);
        var values = opt.AllowedValues;
        for (var i = 0; i < values.Count; i++)
        {
            var value = values[i];
            var selected = string.Equals(currentVal, value, StringComparison.OrdinalIgnoreCase);
            if (UiSelect.Selectable(value, selected))
            {
                var selection = _configuration.Trust.GetOrCreateEncounterSelection(moduleKey);
                if (string.IsNullOrWhiteSpace(selection.PresetId))
                    selection.PresetId = activeModule.ActiveStrategy.ActivePresetId;
                selection.OptionOverrides[opt.OptionKey] = value;
                activeModule.ApplyStrategySelection(selection);
                _coordinator.InvalidateAsyncEpoch();
                _changed = true;
            }
        }
    }

    private void DrawV2TelemetryMetrics()
    {
        var asyncMs = _coordinator.LastAsyncComputeMicroseconds * 0.001f;
        var guardActive = _coordinator.LastGuardDecision.GuardFallbackActive;
        var lagMs = _coordinator.LastSnapshotStalenessMs;
        var capMs = (int)MathF.Round(LatencyBudgetModel.MaxNetworkRttMs);

        MetricGrid.MetricRow(
            App.Loc("trust.metric_async_compute"), // 后台求解耗时
            string.Create(CultureInfo.InvariantCulture, $"{asyncMs:0.0} ms (#{_coordinator.LastCommittedGeneration})"));

        var lagText = guardActive
            ? string.Create(CultureInfo.InvariantCulture, $"{lagMs} / {capMs} ms [{App.Loc(TrustRadarLocKeys.GuardActive)}]")
            : string.Create(CultureInfo.InvariantCulture, $"{lagMs} / {capMs} ms");
        MetricGrid.MetricRow(
            App.Loc("trust.metric_latency_lag"), // 延迟与护栏状态
            lagText,
            highlight: guardActive || lagMs > 130);

        MetricGrid.MetricRow(
            App.Loc("trust.metric_sprint_state"), // 冲刺状态
            FormatSprintState());

        MetricGrid.MetricRow(
            App.Loc("trust.metric_strategy_profile"), // 当前攻略流派
            LocalizeStrategyProfile(_configuration.Trust.ActiveStrategyProfileId));
    }

    private string FormatSprintState()
    {
        if (_coordinator.LastSprintBuffRemainingSec > 0.05f)
            return App.Loc(TrustRadarLocKeys.SprintActive); // 激活
        if (_coordinator.LastSprintReservation.IsReservedForUpcomingMechanic)
            return App.Loc(TrustRadarLocKeys.SprintReserved); // 预留(63s)
        if (_coordinator.LastSprintCooldownSec <= 0.05f)
            return App.Loc(TrustRadarLocKeys.SprintReady); // 就绪
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{App.Loc(TrustRadarLocKeys.SprintCooldown)} {(int)MathF.Ceiling(_coordinator.LastSprintCooldownSec)}s");
    }

    private static string LocalizeStrategyProfile(string? profileId) =>
        TrustSettings.NormalizeStrategyProfileId(profileId) switch
        {
            TrustSettings.StrategyProfileMoogle => App.Loc("trust.strategy_moogle"), // 莫古力
            TrustSettings.StrategyProfileWildUnified => App.Loc("trust.strategy_wild_unified"), // 野队一套
            TrustSettings.StrategyProfileNaPf => App.Loc("trust.strategy_na_pf"), // 欧美服 PF
            _ => App.Loc("trust.strategy_game8") // Game8
        };

    private void DrawEnumSelectable<TEnum>(TEnum option, TEnum current, string label, Action<TEnum> apply)
        where TEnum : struct, Enum
    {
        if (UiSelect.Selectable(label, EqualityComparer<TEnum>.Default.Equals(option, current)))
        {
            apply(option);
            _changed = true;
        }
    }

    private void RunLegacyFileMigration()
    {
        _lastMigrationError = string.Empty;
        _lastMigrationRegistered = false;
        var path = _legacyFilePathInput.Trim();
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            _lastMigrationError = App.Loc("trust.legacy_file_missing"); // 指定的旧版配置文件不存在，请检查路径。
            _lastMigrationResult = null;
            return;
        }

        try
        {
            var json = File.ReadAllText(path);
            _lastMigrationResult = _legacyMigrator.Migrate(json);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or System.Text.Json.JsonException)
        {
            _lastMigrationResult = null;
            _lastMigrationError = App.Loc("trust.legacy_migrate_failed", ex.Message); // 旧配置迁移失败：{0}
        }
    }

    private static void DrawCycleStateBadge(DutyCycleState state, bool enabled)
    {
        if (!enabled || state == DutyCycleState.Stopped)
            StatusBadge.Info(App.Loc("trust.state_stopped")); // 已停止
        else if (state == DutyCycleState.Error)
            StatusBadge.Error(App.Loc("trust.state_error")); // 配置异常
        else if (state == DutyCycleState.Finished)
            StatusBadge.Success(App.Loc("trust.state_finished")); // 已完成
        else
            StatusBadge.Success(App.Loc("trust.state_running")); // 运行中
    }

    private static string FormatSupportedModes(DungeonManifest manifest)
    {
        if (manifest.SupportsTrust && manifest.SupportsDutySupport)
            return "Trust/DS/DF";
        if (manifest.SupportsDutySupport)
            return "DS/DF";
        if (manifest.SupportsTrust)
            return "Trust/DF";
        return "DF";
    }

    private static string LocalizeEntryMode(DutyEntryMode mode) => mode switch
    {
        DutyEntryMode.Trust => App.Loc("trust.entry_mode_trust"), // 亲信战友
        DutyEntryMode.DutySupport => App.Loc("trust.entry_mode_duty_support"), // 剧情辅助器
        _ => App.Loc("trust.entry_mode_duty_finder") // 任务搜索器
    };

    private static string LocalizeRosterStrategy(TrustRosterStrategy strategy) => strategy switch
    {
        TrustRosterStrategy.BalancedLeveling => App.Loc("trust.roster_balanced"), // 均衡练级
        TrustRosterStrategy.LowestLevelFirst => App.Loc("trust.roster_lowest"), // 最低等级优先
        _ => App.Loc("trust.roster_fixed") // 固定编队
    };

    private static string LocalizeRepairMode(TrustRepairMode mode) => mode switch
    {
        TrustRepairMode.Disabled => App.Loc("trust.repair_disabled"), // 关闭
        TrustRepairMode.SelfDarkMatter => App.Loc("trust.repair_self"), // 暗物质自修
        TrustRepairMode.NpcRepair => App.Loc("trust.repair_npc"), // 修理 NPC
        _ => App.Loc("trust.repair_self_then_npc") // 自修优先，回退 NPC
    };

    private static string LocalizeLootRule(TrustLootRule rule) => rule switch
    {
        TrustLootRule.NeedThenGreed => App.Loc("trust.loot_need_greed"), // 需求优先，否则贪婪
        TrustLootRule.GreedOnly => App.Loc("trust.loot_greed"), // 全部贪婪
        TrustLootRule.PassAll => App.Loc("trust.loot_pass"), // 全部放弃
        _ => App.Loc("trust.loot_ignore") // 不自动掷骰
    };

    private static string LocalizeSolveTier(SolveTier tier) => tier switch
    {
        SolveTier.L0Stay => App.Loc("trust.tier_l0_stay"), // L0 原地安全
        SolveTier.L0Analytic => App.Loc("trust.tier_l0_analytic"), // L0 解析直解
        SolveTier.L1CoarseSipp => App.Loc("trust.tier_l1_sipp"), // L1 SIPP 时空走廊
        SolveTier.L2AnalyticRefined => App.Loc("trust.tier_l2_refined"), // L2 局部解析精修
        SolveTier.Unavoidable => App.Loc("trust.tier_unavoidable"), // 不可步行逃脱
        _ => App.Loc("trust.tier_none") // 空闲
    };

    private static string LocalizeMovementOwner(MovementOwner owner) => owner switch
    {
        MovementOwner.UserManualOverride => App.Loc("trust.owner_user"), // 用户手动抢占
        MovementOwner.MicroSolver => App.Loc("trust.owner_micro"), // 微观避险求解器
        MovementOwner.HandoverPending => App.Loc("trust.owner_handover"), // 互斥握手等待
        MovementOwner.MacroNavex => App.Loc("trust.owner_macro"), // 宏观导航
        _ => App.Loc("trust.owner_none") // 空闲
    };
}
