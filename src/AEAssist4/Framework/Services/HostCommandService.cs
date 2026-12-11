using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Localization;
using AEAssist4.Framework.Windows;
using Dalamud.Game.Command;
using Dalamud.Plugin.Services;

namespace AEAssist4.Framework.Services;

/// <summary>
/// 宿主斜杠命令服务：注册 <c>/ae</c> 并按子命令分发（主窗体 / ACR 总览 / 暂停 / 停止 / 设置）。
/// </summary>
[Service]
internal sealed class HostCommandService : IDisposable
{
    public const string MainCommand = "/ae";

    private readonly ICommandManager _commandManager;
    private readonly IChatGui _chatGui;
    private readonly ILocalization _localization;
    private readonly MainWindow _mainWindow;
    private readonly ConfigWindow _configWindow;
    private readonly ICombatRoutineService _combatRoutine;
    private readonly IRotationUiService _rotationUiService;
    private bool _registered;
    private bool _disposed;

    public HostCommandService(
        ICommandManager commandManager,
        IChatGui chatGui,
        ILocalization localization,
        MainWindow mainWindow,
        ConfigWindow configWindow,
        ICombatRoutineService combatRoutine,
        IRotationUiService rotationUiService)
    {
        _commandManager = commandManager;
        _chatGui = chatGui;
        _localization = localization;
        _mainWindow = mainWindow;
        _configWindow = configWindow;
        _combatRoutine = combatRoutine;
        _rotationUiService = rotationUiService;
    }

    /// <summary>向 Dalamud 命令管理器注册宿主命令。</summary>
    public void Register()
    {
        if (_disposed || _registered)
            return;

        _commandManager.AddHandler(MainCommand, new CommandInfo(OnCommand)
        {
            HelpMessage = _localization.Translate("command.ae_help"), // AEAssist4 主命令帮助
            ShowInHelp = true,
        });
        _registered = true;
    }

    private void OnCommand(string _, string arguments) => Dispatch(arguments);

    /// <summary>解析并分发 <c>/ae</c> 后的子命令参数。</summary>
    internal void Dispatch(string arguments)
    {
        var trimmed = (arguments ?? string.Empty).Trim();
        var spaceIdx = trimmed.IndexOf(' ');
        var subcommand = spaceIdx >= 0 ? trimmed[..spaceIdx] : trimmed;

        if (subcommand.Length == 0)
        {
            _mainWindow.IsOpen = !_mainWindow.IsOpen;
            return;
        }

        if (string.Equals(subcommand, "hub", StringComparison.OrdinalIgnoreCase))
        {
            var ui = _rotationUiService.Current;
            if (ui is null)
            {
                _chatGui.PrintError(_localization.Translate("command.no_active_acr")); // 当前未加载或未选中任何 ACR
                return;
            }

            ui.ApplyOverlayLayout(OverlayLayoutEdit.SetHubOpen(ui.OverlayLayout, !ui.OverlayLayout.HubOpen));
            return;
        }

        if (string.Equals(subcommand, "pause", StringComparison.OrdinalIgnoreCase))
        {
            if (_combatRoutine.IsPaused)
            {
                _combatRoutine.IsStopped = false;
                _combatRoutine.IsPaused = false;
                _combatRoutine.IsEnabled = true;
            }
            else
            {
                _combatRoutine.IsStopped = false;
                _combatRoutine.IsEnabled = true;
                _combatRoutine.IsPaused = true;
            }
            return;
        }

        if (string.Equals(subcommand, "stop", StringComparison.OrdinalIgnoreCase))
        {
            _combatRoutine.IsPaused = false;
            _combatRoutine.IsStopped = true;
            _combatRoutine.IsEnabled = false;
            return;
        }

        if (string.Equals(subcommand, "config", StringComparison.OrdinalIgnoreCase))
        {
            _configWindow.IsOpen = !_configWindow.IsOpen;
            return;
        }

        _chatGui.Print(_localization.Translate("command.ae_usage")); // 命令行用法提示
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        if (_registered)
        {
            _registered = false;
            _commandManager.RemoveHandler(MainCommand);
        }
    }
}
