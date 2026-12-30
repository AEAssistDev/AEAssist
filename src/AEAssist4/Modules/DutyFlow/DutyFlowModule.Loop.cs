using AEAssist4.Config;
using AEAssist4.Framework;
using AEAssist4.Framework.Windows;
using AEAssist4.ImGuiEx.Controls;
using AEAssist4.ImGuiEx.Layout;
using AEAssist4.ImGuiEx.Primitives;
using AEAssist4.ImGuiEx.Safety;
using Dalamud.Interface.Utility.Raii;

namespace AEAssist4.DutyFlow;

internal sealed partial class DutyFlowModule
{
    private int _loopTab;
    private int _loopPage;
    private bool _pickLoopSource;
    private bool _copiedLoopPhase;
    private string? _loopLanguage;
    private string[] _loopTabs = [];
    private string[] _loopPages = [];
    private string[] _potionTabs = [];
    private string[] _loopStepNames = [];
    private string[] _repairTabs = [];
    private static readonly string[] Providers = ["AutoRetainer", "CrossSort"];
    private long _nextDependencyCheck;
    private bool _hasCrossSort, _hasAutoRetainer, _hasLifestream;

    private void DrawLoopSettings(DutyRunPlan plan, string lang)
    {
        if (_loopLanguage != lang)
        {
            _loopLanguage = lang;
            _loopTabs = [App.Loc("dutyflow.loop.before"), App.Loc("dutyflow.loop.between"), App.Loc("dutyflow.loop.after")];
            _loopPages = [App.Loc("dutyflow.loop.actions"), App.Loc("dutyflow.loop.order"), App.Loc("dutyflow.loop.parameters"), App.Loc("dutyflow.loop.stop")]; // 操作、顺序、通用参数、停止条件
            _potionTabs = [App.Loc("dutyflow.loop.potion_base"), App.Loc("dutyflow.loop.potion_high"), App.Loc("dutyflow.loop.potion_best")]; // 精炼药、强精炼药、极精炼药
            _loopStepNames = new string[Enum.GetValues<DutyMaintenanceStep>().Length];
            _loopStepNames[(int)DutyMaintenanceStep.Equipment] = App.Loc("dutyflow.loop.equipment"); // 换装与修理
            _loopStepNames[(int)DutyMaintenanceStep.ExtractMateria] = App.Loc("dutyflow.loop.materia"); // 精炼魔晶石
            _loopStepNames[(int)DutyMaintenanceStep.OpenCoffer] = App.Loc("dutyflow.loop.coffer"); // 开箱
            _loopStepNames[(int)DutyMaintenanceStep.Desynthesize] = App.Loc("dutyflow.loop.desynth"); // 分解
            _loopStepNames[(int)DutyMaintenanceStep.Restock] = App.Loc("dutyflow.loop.restock"); // 补货
            _loopStepNames[(int)DutyMaintenanceStep.Supplies] = App.Loc("dutyflow.loop.supplies"); // 食物、精炼药和指南
            _loopStepNames[(int)DutyMaintenanceStep.Company] = App.Loc("dutyflow.loop.company"); // 交装与军票兑换
            _repairTabs = [App.Loc("dutyflow.loop.off"), App.Loc("dutyflow.loop.dark"), App.Loc("dutyflow.loop.npc"), App.Loc("dutyflow.loop.both")];
        }

        UiLayout.Divider();
        UiText.Label(App.Loc("dutyflow.loop.title"));
        var options = plan.LoopOptions;
        if (SegmentedTabs.Draw("##df-loop-page", _loopPages, ref _loopPage))
            _pickLoopSource = _copiedLoopPhase = false;
        if (_loopPage == 3)
        {
            DrawLoopStops(options);
            return;
        }
        if (_loopPage == 2)
        {
            DrawLoopParameters(plan);
            DrawLoopDependencies(options);
            return;
        }
        if (SegmentedTabs.Draw("##df-loop-phase", _loopTabs, ref _loopTab))
            _pickLoopSource = _copiedLoopPhase = false;
        var phase = (DutyLoopPhase)(1 << _loopTab);
        options.EnabledPhases = TogglePhase("dutyflow.loop.enabled", options.EnabledPhases, phase);
        if (!options.Enabled(phase))
            UiText.Wrapped(App.Loc("dutyflow.loop.disabled_hint")); // 保留配置，跳过整个阶段
        if (_loopPage == 1)
        {
            DrawLoopOrder(options, phase);
            return;
        }
        DrawLoopCopy(options, phase);
        using (UiLayout.Disabled(!options.Enabled(phase)))
            DrawLoopActions(plan, phase);
        DrawLoopDependencies(options);
    }

    private void DrawLoopCopy(DutyLoopOptions options, DutyLoopPhase phase)
    {
        var accent = UiColors.Accent();
        if (IslandButton.Draw("##df-copy-phase", App.Loc("dutyflow.loop.copy"), IslandButtonKind.Chip, accent, isOn: _pickLoopSource)) // 从其他阶段复制
        {
            _pickLoopSource = !_pickLoopSource;
            _copiedLoopPhase = false;
        }
        if (_pickLoopSource)
        {
            UiBanner.Warning(App.Loc("dutyflow.loop.copy_hint")); // 复制前说明会清除目标阶段的交装、兑换等选择
            for (var i = 0; i < _loopTabs.Length; i++)
            {
                if (i == _loopTab) continue;
                using var id = ImRaii.PushId(_loopTabs[i]);
                if (!IslandButton.Draw("##df-source", _loopTabs[i], IslandButtonKind.Bordered, accent)) continue;
                options.CopyPhase((DutyLoopPhase)(1 << i), phase);
                _changed = _copiedLoopPhase = true;
                _pickLoopSource = false;
                break;
            }
        }
        if (_copiedLoopPhase)
            UiText.Wrapped(App.Loc("dutyflow.loop.copied_hint")); // 重新勾选需要授权的操作
    }

    private void DrawLoopActions(DutyRunPlan plan, DutyLoopPhase phase)
    {
        var options = plan.LoopOptions;
        UiText.Label(App.Loc("dutyflow.loop.summary"));
        if (phase != DutyLoopPhase.After)
        {
            var equip = plan.AutoEquipRecommendedGear ? options.EquipPhases : DutyLoopPhase.None;
            var newEquip = TogglePhase("dutyflow.loop.gear", equip, phase);
            if (newEquip != equip)
            {
                options.EquipPhases = newEquip;
                plan.AutoEquipRecommendedGear = newEquip != DutyLoopPhase.None;
            }
            UiTooltip.ForLast(App.Loc("dutyflow.loop.gear_hint"));
        }
        var repair = EffectiveRepairPhases(plan);
        var nextRepair = TogglePhase("dutyflow.loop.repair", repair, phase);
        if (repair != nextRepair)
            SetRepairPhases(plan, nextRepair);
        if (phase != DutyLoopPhase.After)
        {
            if (plan.FoodItemId != 0)
                options.FoodPhases = TogglePhase("dutyflow.loop.eat", options.FoodPhases, phase);
            options.PotionPhases = TogglePhase("dutyflow.loop.potion", options.PotionPhases, phase);
            if ((options.PotionPhases & phase) != 0)
            {
                UiText.Label(App.Loc("dutyflow.loop.potion_shared")); // 各阶段共用一种精炼药
                var potion = options.PotionItemId switch { 7059 => 0, 19885 => 1, _ => 2 };
                if (SegmentedTabs.Draw("##df-loop-potion", _potionTabs, ref potion))
                {
                    options.PotionItemId = potion switch { 0 => 7059u, 1 => 19885u, _ => 27960u };
                    _changed = true;
                }
            }
            options.ManualPhases = TogglePhase("dutyflow.loop.manual", options.ManualPhases, phase);
        }
        options.InventoryPhases = TogglePhase("dutyflow.loop.slots", options.InventoryPhases, phase);
        UiLayout.Spacer();
        UiText.Label("CrossSort");
        UiText.Wrapped(App.Loc("dutyflow.loop.cross_hint")); // 在 CrossSort 按角色授权并配置两个白名单和补货清单
        options.MateriaPhases = TogglePhase("dutyflow.loop.materia", options.MateriaPhases, phase);
        options.CofferPhases = TogglePhase("dutyflow.loop.coffer", options.CofferPhases, phase);
        options.DesynthPhases = TogglePhase("dutyflow.loop.desynth", options.DesynthPhases, phase);
        options.RestockPhases = TogglePhase("dutyflow.loop.restock", options.RestockPhases, phase);
        UiLayout.Spacer();
        UiText.Label(App.Loc("dutyflow.loop.company")); // 军团
        var cross = options.TurnInProvider == DutyTurnInProvider.CrossSort;
        options.TurnInPhases = TogglePhase(cross ? "dutyflow.loop.turn" : "dutyflow.loop.ar", options.TurnInPhases, phase);
        options.ExchangePhases = TogglePhase("dutyflow.loop.exchange", options.ExchangePhases, phase);
    }

    private void DrawLoopOrder(DutyLoopOptions options, DutyLoopPhase phase)
    {
        UiText.Wrapped(App.Loc("dutyflow.loop.order_hint")); // 只执行已勾选的步骤，最后再查背包
        var order = options.Order(phase);
        // 结束后不补给。隐藏这一步，但保留它在复制给其他阶段时的位置。
        Span<int> visible = stackalloc int[order.Length];
        var count = 0;
        for (var i = 0; i < order.Length; i++)
            if (phase != DutyLoopPhase.After || order[i] != DutyMaintenanceStep.Supplies)
                visible[count++] = i;

        var accent = UiColors.Accent();
        var from = -1;
        var to = -1;
        for (var i = 0; i < count; i++)
        {
            var step = order[visible[i]];
            var label = phase == DutyLoopPhase.After && step == DutyMaintenanceStep.Equipment
                ? App.Loc("dutyflow.loop.repair") : _loopStepNames[(int)step];
            using var id = ImRaii.PushId(label);
            if (IslandButton.Draw("##df-up", App.Loc("dutyflow.loop.up"), IslandButtonKind.Chip, accent, enabled: i > 0)) // 上移
                (from, to) = (visible[i], visible[i - 1]);
            UiLayout.SameLine();
            if (IslandButton.Draw("##df-down", App.Loc("dutyflow.loop.down"), IslandButtonKind.Chip, accent, enabled: i + 1 < count)) // 下移
                (from, to) = (visible[i], visible[i + 1]);
            UiLayout.SameLine();
            UiText.Wrapped(label);
        }
        // 一帧画完再交换，避免同一行在这一帧里出现两次。
        if (from >= 0)
        {
            (order[from], order[to]) = (order[to], order[from]);
            _changed = true;
        }
    }

    private void DrawLoopStops(DutyLoopOptions options)
    {
        UiText.Wrapped(App.Loc("dutyflow.loop.stop_hint")); // 任一条件达到目标即停止，0 表示不限
        options.StopLevel = LoopNumber("dutyflow.loop.stop_level", options.StopLevel, 0, 100);
        options.StopItemLevel = LoopNumber("dutyflow.loop.stop_ilvl", options.StopItemLevel, 0, 9999);
        UiLayout.Spacer();
        options.StopItemId = (uint)LoopNumber("dutyflow.loop.stop_item", (int)options.StopItemId, 0, 999999);
        options.StopItemQuantity = LoopNumber("dutyflow.loop.stop_quantity", options.StopItemQuantity, 0, 999999);
        if (options.StopItemId == 0 && options.StopItemQuantity == 0) return;
        var item = options.StopItemId == 0 ? null : _data.GetItemName(options.StopItemId);
        if (!string.IsNullOrEmpty(item)) UiText.Wrapped(item);
        if (string.IsNullOrEmpty(item) || options.StopItemQuantity == 0)
            UiBanner.Warning(App.Loc("dutyflow.loop.stop_item_hint")); // 物品和数量要同时填写
    }

    internal static DutyLoopPhase EffectiveRepairPhases(DutyRunPlan plan)
        => plan.RepairMode == DutyRepairMode.Disabled ? DutyLoopPhase.None : plan.LoopOptions.RepairPhases;

    internal static void SetRepairPhases(DutyRunPlan plan, DutyLoopPhase phases)
    {
        plan.LoopOptions.RepairPhases = phases;
        if (phases != DutyLoopPhase.None && plan.RepairMode == DutyRepairMode.Disabled)
            plan.RepairMode = DutyRepairMode.SelfThenNpc;
    }

    private void DrawLoopParameters(DutyRunPlan plan)
    {
        var options = plan.LoopOptions;
        UiText.Label(App.Loc("dutyflow.loop.shared"));
        if (EffectiveRepairPhases(plan) != DutyLoopPhase.None)
        {
            var mode = (int)plan.RepairMode;
            UiText.Label(App.Loc("dutyflow.loop.repair"));
            if (SegmentedTabs.Draw("##df-repair-mode", _repairTabs, ref mode))
            {
                plan.RepairMode = (DutyRepairMode)mode;
                if (plan.RepairMode == DutyRepairMode.Disabled)
                    SetRepairPhases(plan, DutyLoopPhase.None);
                _changed = true;
            }
            if (mode != 0)
                plan.RepairThresholdPercent = LoopNumber("dutyflow.loop.dur", plan.RepairThresholdPercent, 1, 99);
            if (mode >= 2)
                plan.NpcRepairSearchRangeYalms = LoopNumber("dutyflow.loop.range", plan.NpcRepairSearchRangeYalms, 5, 60);
        }

        if (options.InventoryPhases != 0)
            options.MinimumFreeSlots = LoopNumber("dutyflow.loop.minimum", options.MinimumFreeSlots, 1, 140);
        if (options.TurnInPhases != 0)
        {
            UiText.Label(App.Loc("dutyflow.loop.provider"));
            var provider = (int)options.TurnInProvider;
            if (SegmentedTabs.Draw("##df-provider", Providers, ref provider))
            {
                options.TurnInProvider = (DutyTurnInProvider)provider;
                options.TurnInPhases = DutyLoopPhase.None;
                _changed = true;
            }
            options.TurnInBelowSlots = LoopNumber("dutyflow.loop.below", options.TurnInBelowSlots, 1, 140);
        }
        if (options.ExchangePhases != 0)
        {
            options.ExchangeAbove = LoopNumber("dutyflow.loop.above", options.ExchangeAbove, 1, 99999);
            options.KeepSeals = LoopNumber("dutyflow.loop.keep", options.KeepSeals, 0, 99999);
            options.ExchangeItemId = (uint)LoopNumber("dutyflow.loop.item", (int)options.ExchangeItemId, 0, 999999);
            var name = options.ExchangeItemId == 0 ? null : _data.GetItemName(options.ExchangeItemId);
            if (!string.IsNullOrEmpty(name))
                UiText.Wrapped(name);
            if (string.IsNullOrEmpty(name) || options.ExchangeAbove <= options.KeepSeals)
                UiBanner.Warning(App.Loc("dutyflow.loop.bad_hint"));
            options.MaxExchangeQuantity = LoopNumber("dutyflow.loop.qty", options.MaxExchangeQuantity, 1, 99);
        }
        if ((options.TurnInPhases | options.ExchangePhases) != 0)
        {
            var travel = options.TravelToCompany;
            if (ConfigCheckbox.Draw(SettingSearch.Label("dutyflow.loop.travel"), ref travel))
            {
                options.TravelToCompany = travel;
                _changed = true;
            }
        }
        if ((options.InventoryPhases | options.TurnInPhases | options.ExchangePhases | LoopItemPhases(options)) != 0)
            options.TimeoutSec = LoopNumber("dutyflow.loop.timeout", options.TimeoutSec, 1, 1800);
        if (plan.FoodItemId != 0)
            plan.FoodRefreshRemainingSec = LoopNumber("dutyflow.loop.food", plan.FoodRefreshRemainingSec, 30, 1800);
        plan.ExitDutyDelaySec = LoopNumber("dutyflow.loop.exit", plan.ExitDutyDelaySec, 0, 30);
        options.BetweenDelaySec = LoopNumber("dutyflow.loop.delay", options.BetweenDelaySec, 0, 600);
    }

    private static DutyLoopPhase LoopItemPhases(DutyLoopOptions options)
        => options.MateriaPhases | options.CofferPhases | options.DesynthPhases | options.RestockPhases;

    private void DrawLoopDependencies(DutyLoopOptions options)
    {
        var company = (options.TurnInPhases | options.ExchangePhases) & options.EnabledPhases;
        var items = LoopItemPhases(options) & options.EnabledPhases;
        if ((company | items) == 0) return;
        if (_clock.ElapsedMs >= _nextDependencyCheck)
        {
            _nextDependencyCheck = _clock.ElapsedMs + 2000;
            _hasCrossSort = _hasAutoRetainer = _hasLifestream = false;
            foreach (var plugin in _pluginInterface.InstalledPlugins)
            {
                if (!plugin.IsLoaded) continue;
                _hasCrossSort |= plugin.InternalName == "CrossSort";
                _hasAutoRetainer |= plugin.InternalName == "AutoRetainer";
                _hasLifestream |= plugin.InternalName == "Lifestream";
            }
        }
        var ar = (options.TurnInPhases & options.EnabledPhases) != 0 && options.TurnInProvider == DutyTurnInProvider.AutoRetainer;
        var cs = (options.ExchangePhases & options.EnabledPhases) != 0 || (company != 0 && !ar);
        if (ar) UiBanner.Warning(App.Loc("dutyflow.loop.arrisk_hint"));
        if (cs) UiBanner.Warning(App.Loc("dutyflow.loop.risk_hint"));
        var missing = App.Loc("dutyflow.loop.missing");
        if (ar && !_hasAutoRetainer) UiText.Wrapped($"{missing} · AutoRetainer");
        if ((cs || items != 0) && !_hasCrossSort) UiText.Wrapped($"{missing} · CrossSort");
        if (company != 0 && options.TravelToCompany && !_hasLifestream) UiText.Wrapped($"{missing} · Lifestream");
    }

    private DutyLoopPhase TogglePhase(string key, DutyLoopPhase phases, DutyLoopPhase phase)
    {
        var on = (phases & phase) != 0;
        if (!ConfigCheckbox.Draw(SettingSearch.Label(key), ref on)) return phases;
        _changed = true;
        return on ? phases | phase : phases & ~phase;
    }

    private float LoopNumber(string key, float value, int minimum, int maximum)
    {
        var next = LoopNumber(key, (int)value, minimum, maximum);
        return next == (int)value ? value : next;
    }

    private int LoopNumber(string key, int value, int minimum, int maximum)
    {
        var label = SettingSearch.Label(key);
        using (UiLayout.WithLabeledItemWidth(RunCountInputWidth, label))
            if (UiInput.DigitsInt(label, ref value, minimum, maximum)) _changed = true;
        return value;
    }
}
