using System.Windows;

namespace AEAssist4.ReleaseTool;

// WPF 入口：无参数时打开主窗口；带 --publish / --dry-run / --validate-only 时走 CLI 并以退出码结束。
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args.Length > 0)
        {
            var exitCode = CliRunner.Run(e.Args);
            Shutdown(exitCode);
            return;
        }

        var window = new MainWindow();
        MainWindow = window;
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        window.Show();
    }
}
