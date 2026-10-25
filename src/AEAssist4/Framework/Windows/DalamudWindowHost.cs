using AEAssist4.Framework.Di;
using Dalamud.Interface.Windowing;

namespace AEAssist4.Framework.Windows;

// `IWindowHost` 的生产实现：薄薄一层包住 Dalamud 的 `WindowSystem`。
//
// **它不复制 `WindowSystem` 的任何判据**：显隐、`DrawConditions`、焦点管理、窗口位置/尺寸的持久化
// 全在 Dalamud 里，这里只是三个转发。这一层存在的唯一理由是给模拟环境留一个替换点
// （理由见 `IWindowHost` 的注释：`WindowSystem.Draw()` 在 Dalamud 进程之外永久阻塞）。
//
// 窗口 ID 的命名空间仍是 `AEAssist4`（`WindowSystem` 的构造参数）——改成别的话，
// 用户存下来的 `imgui.ini` 位置会全部失效。
[Service(typeof(IWindowHost))]
internal sealed class DalamudWindowHost : IWindowHost
{
    private readonly WindowSystem _windows = new("AEAssist4");

    public void Add(Window window) => _windows.AddWindow(window);

    public void Draw() => _windows.Draw();

    public void RemoveAll() => _windows.RemoveAllWindows();
}
