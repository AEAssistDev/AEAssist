using AEAssist4.CombatRoutine.Repository;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Config;
using AEAssist4.Framework;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Modules;
using AEAssist4.Framework.Services;
using AEAssist4.ImGuiEx.Controls;
using AEAssist4.ImGuiEx.Layout;
using AEAssist4.ImGuiEx.Primitives;
using PageUi = AEAssist4.Framework.Windows.PageUi;
using Dalamud.Plugin;

namespace AEAssist4.CombatRoutine;

// CombatRoutine 模块：顶部状态与弹窗快捷发射器 + 单层 3 页签（概览与时间轴 / ACR 仓库 / 开发者）。
[Module]
public sealed class CombatRoutineModule : IModule
{
    private readonly ICombatRoutineService _combatRoutine;
    private readonly RotationPanel _rotationPanel;
    private readonly string[] _tabLabels = new string[RotationPanel.MainTabKeys.Length];

    public CombatRoutineModule(ICombatRoutineService combatRoutine, RotationManager rotationManager,
        IRotationUiService uiService, IBindingDispatcher bindingDispatcher,
        Configuration configuration, IDalamudPluginInterface pluginInterface, HotkeyCapture hotkeyCapture,
        IMemApiIcon icons, AcrRepositoryService repositoryService, IClock? clock = null,
        RuntimePathLayout? pathLayout = null, TimelineRepositoryService? timelineRepositoryService = null)
    {
        _combatRoutine = combatRoutine;
        _rotationPanel = new RotationPanel(combatRoutine, rotationManager, bindingDispatcher,
            configuration, pluginInterface, hotkeyCapture, icons, repositoryService, uiService, clock, pathLayout,
            timelineRepositoryService);
    }

    public ModuleInfo Info { get; } = new("combat", "module.combat", ModuleOrder.CombatRoutine, "");

    public void Update() { }

    public void DrawContent()
    {

        if (PageUi.Native == null)
        {
            _rotationPanel.DrawHeaderCard();
            PageUi.Space();
        }
        var tabKeys = RotationPanel.MainTabKeys;
        for (var i = 0; i < _tabLabels.Length; i++)
            _tabLabels[i] = App.Loc(tabKeys[i]); // 主页签：概览与时间轴 / 时间轴仓库 / ACR 仓库 / 开发者

        var activeTab = PageUi.Tabs("##combat-module-tabs", _tabLabels);
        // 切页签时下面的内容淡入并滑到位。
        if (PageUi.Native != null)
            _rotationPanel.DrawHeaderCard();
        using var page = PageUi.Page("##combat-module-page", activeTab);
        PageUi.Space();

        if (activeTab == 0)
            _rotationPanel.DrawOverview();
        else if (activeTab == 1)
            _rotationPanel.DrawTimelineRepositories();
        else if (activeTab == 2)
            _rotationPanel.DrawRepositories();
        else
            _rotationPanel.DrawDeveloper(_combatRoutine.Snapshot);
    }

    public void OnSelected() { }

    public void OnDeselected() { }
}
