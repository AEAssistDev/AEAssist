using AEAssist4.CombatRoutine.Repository;
using AEAssist4.Config;
using AEAssist4.Framework.Modules;
using AEAssist4.ImGuiEx.Controls;
using AEAssist4.ImGuiEx.Layout;
using AEAssist4.ImGuiEx.Primitives;
using Dalamud.Plugin;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Windows;
using AEAssist4.Framework.Services;

namespace AEAssist4.CombatRoutine;

// CombatRoutine 模块：顶层用 TabBar 分成"战斗循环"（用户日常操作）、"外部 ACR"（仓库探查与按需下载）和"开发者"（调试诊断）三个页签。
// 用户页只放开关、选择器、ACR 设置；外部 ACR 页管理 GitHub/Gitee 等仓库源；开发者页收纳重载、运行状态、诊断面板。
[Module]
public sealed class CombatRoutineModule : IModule
{
    private readonly ICombatRoutineService _combatRoutine;
    private readonly RotationPanel _rotationPanel;
    private readonly string[] _tabLabels = new string[3];

    public CombatRoutineModule(ICombatRoutineService combatRoutine, RotationManager rotationManager,
        IRotationUiService uiService, IBindingDispatcher bindingDispatcher,
        Configuration configuration, IDalamudPluginInterface pluginInterface, HotkeyCapture hotkeyCapture,
        IMemApiIcon icons, AcrRepositoryService repositoryService)
    {
        _combatRoutine = combatRoutine;
        _rotationPanel = new RotationPanel(combatRoutine, rotationManager, bindingDispatcher,
            configuration, pluginInterface, hotkeyCapture, icons, repositoryService);
    }

    public ModuleInfo Info { get; } = new("combat", "module.combat", ModuleOrder.CombatRoutine, "");

    // 热键录制只属于热键页，而这一页可以在任何一帧消失（切页签、切模块、关窗口）。
    // `Update` 是唯一每帧都会到的钩子（与窗口开没开无关），所以"离开这一页就作废录制"挂在这里，
    // 而不是挂在绘制上：绘制只在这一页可见时才跑，看不见的时候正是最需要清理的时候。
    public void Update() => _rotationPanel.TickHotkeyRecording();

    public void DrawContent()
    {
        // ── 顶部工具栏：启用调度、暂停、停止，始终可见 ──
        ConfigCheckbox.Draw(App.Loc("combat.enabled"), _combatRoutine.IsEnabled, enabled => // 启用调度
            _combatRoutine.IsEnabled = enabled);

        UiLayout.SameLine(() => ConfigCheckbox.Draw(App.Loc("combat.paused"), _combatRoutine.IsPaused, paused => // 暂停
            _combatRoutine.IsPaused = paused));

        UiLayout.SameLine(() => ConfigCheckbox.Draw(App.Loc("combat.stopped"), _combatRoutine.IsStopped, stopped => // 停止
            _combatRoutine.IsStopped = stopped));

        if (_combatRoutine.NoCastingStatusId is { } statusId)
            StatusBadge.Warning(App.Loc("combat.no_casting_status", statusId)); // 临时停手（状态 ID {0}）

        UiLayout.Divider();

        // ── 页签：战斗循环 / 外部 ACR / 开发者 ──
        // 用 `SegmentedTabs`：一次画完、返回选中索引，没有 BeginTabBar/BeginTabItem/EndTabItem 要配对。
        // 这三层若各包一个 try/finally，正文里任何一处抛异常都要靠 finally 把三层栈补齐才不至于错位。
        _tabLabels[0] = App.Loc("combat.tab_user");         // 战斗循环
        _tabLabels[1] = App.Loc("combat.tab_repositories"); // 外部 ACR
        _tabLabels[2] = App.Loc("combat.tab_dev");          // 开发者
        var activeTab = SegmentedTabs.Draw("##combat-module-tabs", _tabLabels);
        if (activeTab == 0)
            _rotationPanel.DrawUser();
        else if (activeTab == 1)
            _rotationPanel.DrawRepositories();
        else
            _rotationPanel.DrawDeveloper(_combatRoutine.Snapshot);
    }

    public void OnSelected() { }

    public void OnDeselected() { }
}
