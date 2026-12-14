using AEAssist4.Config;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Services;
using AEAssist4.Framework.Log;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;

namespace AEAssist4.Framework.Windows;

// 原生主界面独立接收输入。恢复图标与兼容浮层保留 Dalamud 的窗口管理。
[Service(typeof(IWindowHost))]
internal sealed class DalamudWindowHost(IUiBuilder ui, IClock clock, Configuration configuration, HostWindowSwitchboard board) : IWindowHost
{
    private readonly WindowSystem _windows = new("AEAssist4");

    // 独立调度经典主窗口，避免原生模式下重复显示和消费同一次点击。
    private readonly WindowSystem _classic = new("AEAssist4");
    private MainWindow? _main;

    public void Add(Window window)
    {
        if (window is MainWindow main)
        {
            _main = main;
            _classic.AddWindow(main);
            ui.HideUi += main.HideTerminal;
        }
        else _windows.AddWindow(window);
    }

    public void Draw()
    {
        if (_main != null && !_main.SelectRenderer(configuration.UseRhineLab, board))
            _classic.Draw();
        else if (_main != null)
        {
            try
            {
                var owner = ui.WindowHandlePtr;
                if (owner != 0) _main.NativeFrame(owner, clock.ElapsedMs);
                else _main.HideTerminal();
            }
            catch (Exception error)
            {
                // 原生窗口创建失败后仍能通过经典设置页继续操作。
                configuration.UseRhineLab = false;
                _main.SelectRenderer(false, board);
                CoreLogger.Error($"Native terminal failed: {error}");
            }
        }
        _windows.Draw();
    }

    public void RemoveAll()
    {
        if (_main != null)
        {
            ui.HideUi -= _main.HideTerminal;
            _main.DisposeTerminal();
            _main = null;
        }
        _classic.RemoveAllWindows();
        _windows.RemoveAllWindows();
    }
}
