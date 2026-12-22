using AEAssist4.Config;
using AEAssist4.Framework.Localization;
using AEAssist4.Framework.Modules;
using AEAssist4.ImGuiEx.Controls;
using AEAssist4.ImGuiEx.Layout;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin;

namespace AEAssist4.DutyFlow;

/// <summary>ImGui Islands settings page for pure-JSON DutyFlow automation.</summary>
internal sealed class DutyFlowModule : IModule
{
    private readonly Configuration _configuration;
    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly ILocalization _localization;
    private readonly DutyFlowService _service;

    /// <summary>Constructs the DutyFlow module UI page.</summary>
    public DutyFlowModule(
        Configuration configuration,
        IDalamudPluginInterface pluginInterface,
        ILocalization localization,
        DutyFlowService service)
    {
        _configuration = configuration;
        _pluginInterface = pluginInterface;
        _localization = localization;
        _service = service;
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

                ImGui.TextUnformatted(_localization.Translate(
                    "dutyflow.status_line",
                    _service.CycleState.ToString(),
                    _service.CurrentNodeIndex,
                    _service.TotalNodes,
                    _service.MovementOwner.ToString())); // 流程状态摘要
            }
        }.Draw();

        if (changed)
        {
            settings.Normalize();
            _configuration.Save(_pluginInterface);
        }
    }

    /// <inheritdoc />
    public void OnSelected() { }

    /// <inheritdoc />
    public void OnDeselected() { }
}
