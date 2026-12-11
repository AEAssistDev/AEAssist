using AEAssist4.Framework.Windows;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace AEAssist4.Simulator.DalamudMock;

// `IWindowHost` 的模拟实现：把注册进来的窗口用裸 ImGui 画出来，替掉 Dalamud 的 `WindowSystem`。
//
// 为什么必须换掉生产那一份：`WindowSystem.Draw()` 会去问 Dalamud 自己的服务容器
// （`Service<DalamudConfiguration>.GetNullable(ExceptionPropagationMode)`），而那个调用在 Dalamud
// 进程之外永久阻塞——实测 5 秒不返回；在模拟器里表现为第一帧就停在那里，没有异常、没有日志、
// 窗口留在屏幕上（`Service<T>` 是 internal，宿主外连"它抛什么"都问不出来）。
// 这不是概率问题，是结构性的：它背后的服务容器只存在于 Dalamud 进程里。
//
// 形状必须与生产实现对齐的部分只有三件：
// ①`IsOpen` 为假的窗口整份不画；
// ②窗口的 `Draw()` 只画内容，壳（`ImGui.Begin/End`）由宿主起——生产也是这么分工的；
// ③窗口标题就是 `Window.WindowName`，所以 ImGui 的窗口 ID 与真机一致（同一个 ini 段、同一个位置）。
//
// 它不实现焦点管理、窗口位置/尺寸持久化、`DrawConditions`、ATK 事件抑制这些 Dalamud 内建行为：
// 模拟器里没有那些输入（没有 ATK、没有 Dalamud 的服务上下文），编一份只会在"看起来对"与
// "真的对"之间造假。缺什么就在这份注释里说清楚，别让它看起来像"应该和真机一样"。
public sealed class MockWindowHost : IWindowHost
{
    private readonly List<Window> _windows = [];

    /// <summary>注册进来的窗口（注册顺序）。测试靠它断言"生产窗口是从同一条路径注册的"。</summary>
    public IReadOnlyList<Window> Windows => _windows;

    public void Add(Window window) => _windows.Add(window);

    public void RemoveAll() => _windows.Clear();

    public void Draw()
    {
        foreach (var window in _windows)
        {
            if (!window.IsOpen)
                continue;

            if (window.SizeConstraints is { } constraints)
                ImGui.SetNextWindowSizeConstraints(constraints.MinimumSize, constraints.MaximumSize);

            // 用户点标题栏上的 X 时 ImGui 把 open 置假——与真机一样，关掉就是关掉。
            var open = true;
            if (ImGui.Begin(window.WindowName, ref open, ImGuiWindowFlags.NoCollapse))
                window.Draw();
            // `Begin` 返回 false（被裁剪等）仍然必须 `End`，否则 ImGui 的窗口栈错位。
            ImGui.End();
            window.IsOpen = open;
        }
    }
}
