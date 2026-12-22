using AEAssist4.Config;
using AEAssist4.Framework.Localization;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Modules;
using AEAssist4.Framework.Services;
using AEAssist4.ImGuiEx.Controls;
using AEAssist4.ImGuiEx.Layout;
using AEAssist4.ImGuiEx.Primitives;
using AEAssist4.Movement;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin;

namespace AEAssist4.DutyFlow;

/// <summary>ImGui Islands settings page for pure-JSON DutyFlow automation.</summary>
internal sealed class DutyFlowModule : IModule
{
    private const float FoodComboWidth = 260f;
    private const long FoodRefreshIntervalMs = 2_000;

    private readonly Configuration _configuration;
    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly ILocalization _localization;
    private readonly DutyFlowService _service;
    private readonly MovementArbiter _movementArbiter;
    private readonly IMemApiData _data;
    private readonly IMemApiAction _action;
    private readonly IClock _clock;
    private readonly Action _drawFoodOptions;
    private readonly List<FoodItemInfo> _ownedFoods = [];
    private bool _foodChanged;
    private long _nextFoodRefreshMs;

    /// <summary>Constructs the DutyFlow module UI page.</summary>
    public DutyFlowModule(
        Configuration configuration,
        IDalamudPluginInterface pluginInterface,
        ILocalization localization,
        DutyFlowService service,
        MovementArbiter movementArbiter,
        IMemApiData data,
        IMemApiAction action,
        IClock clock)
    {
        _configuration = configuration;
        _pluginInterface = pluginInterface;
        _localization = localization;
        _service = service;
        _movementArbiter = movementArbiter;
        _data = data;
        _action = action;
        _clock = clock;
        _drawFoodOptions = DrawFoodOptions;
    }

    /// <inheritdoc />
    public ModuleInfo Info => new(
        "dutyflow",
        _localization.Translate("module.dutyflow"), // 副本流程
        ModuleOrder.DutyFlow,
        _localization.Translate("dutyflow.subtitle")); // 纯 JSON 副本流程与自动进退本

    /// <inheritdoc />
    public void DrawContent()
    {
        var settings = _configuration.DutyFlow;
        var changed = false;

        new Card
        {
            Id = "dutyflow_core_card",
            Label = _localization.Translate("dutyflow.core_card"), // 副本流程控制
            ContentsAction = () =>
            {
                var enabled = settings.Enabled;
                if (ConfigCheckbox.Draw(_localization.Translate("dutyflow.enabled"), ref enabled)) // 启用自动副本流程
                {
                    if (enabled)
                        _service.StartCycle();
                    else
                        _service.StopCycle();
                    changed = true;
                }

                var runPlan = settings.GetActiveRunPlan();
                var runCount = runPlan.TargetRunCount;
                using (UiLayout.Disabled(enabled))
                {
                    if (UiInput.SliderInt(_localization.Translate("dutyflow.run_count"), ref runCount, 0, DutyRunPlan.MaxTargetRunCount)) // 运行次数（0 为一直运行）
                    {
                        runPlan.TargetRunCount = runCount;
                        changed = true;
                    }

                    using (UiLayout.WithItemWidth(FoodComboWidth))
                        UiSelect.Combo(_localization.Translate("dutyflow.food"), FoodPreview(runPlan.FoodItemId), _drawFoodOptions); // 排本前自动吃食物
                    UiTooltip.ForLast(_localization.Translate("dutyflow.food_hint")); // 只列出背包里的食物…
                    changed |= _foodChanged;
                    _foodChanged = false;
                }

                if (_service.FoodIssue == DutyFoodIssue.NotOwned)
                    ImGui.TextWrapped(_localization.Translate("dutyflow.food_not_owned")); // 背包里没有所选食物，已直接排本
                else if (_service.FoodIssue == DutyFoodIssue.NotConfirmed)
                    ImGui.TextWrapped(_localization.Translate("dutyflow.food_not_confirmed")); // 没能吃上食物，已直接排本

                ImGui.TextUnformatted(_localization.Translate(
                    "dutyflow.status_line",
                    _service.CycleState.ToString(),
                    _service.CurrentNodeIndex,
                    _service.TotalNodes,
                    _movementArbiter.Owner.ToString())); // 流程状态摘要
                if (_service.ErrorDetail.Length > 0)
                    ImGui.TextWrapped(_localization.Translate("dutyflow.stopped_reason", _service.ErrorDetail)); // 停止原因
            }
        }.Draw();

        if (changed)
        {
            settings.Normalize();
            _configuration.Save(_pluginInterface);
        }
    }

    /// <inheritdoc />
    public void OnSelected() => RefreshOwnedFoods();

    /// <inheritdoc />
    public void OnDeselected() { }

    private void DrawFoodOptions()
    {
        // 选项打开期间背包可能变化，限频重扫即可。
        if (_clock.ElapsedMs >= _nextFoodRefreshMs)
            RefreshOwnedFoods();

        var plan = _configuration.DutyFlow.GetActiveRunPlan();
        if (UiSelect.Selectable(_localization.Translate("dutyflow.food_off"), plan.FoodItemId == 0u)) // 不吃
            ChooseFood(plan, 0u);
        foreach (var food in _ownedFoods)
        {
            if (UiSelect.Selectable(food.Name, plan.FoodItemId == food.ItemId))
                ChooseFood(plan, food.ItemId);
        }
    }

    private void ChooseFood(DutyRunPlan plan, uint itemId)
    {
        plan.FoodItemId = itemId;
        _foodChanged = true;
    }

    private void RefreshOwnedFoods()
    {
        _nextFoodRefreshMs = _clock.ElapsedMs + FoodRefreshIntervalMs;
        _ownedFoods.Clear();
        foreach (var food in _data.GetFoodItems())
        {
            if (_action.ReadItemState(food.ItemId).Owned)
                _ownedFoods.Add(food);
        }
    }

    private string FoodPreview(uint itemId) =>
        itemId == 0u
            ? _localization.Translate("dutyflow.food_off") // 不吃
            : _data.GetItemName(itemId) ?? _localization.Translate("config.potion_unknown"); // （已失效，请重新选择）
}
