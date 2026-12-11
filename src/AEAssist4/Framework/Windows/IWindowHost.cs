using Dalamud.Interface.Windowing;

namespace AEAssist4.Framework.Windows;

// 窗口壳宿主接口：隔离 WindowSystem 注册与绘制，便于在 Dalamud 进程外（WindowSystem.Draw 会阻塞）替换为 MockWindowHost。
// 生产实现为 DalamudWindowHost。
public interface IWindowHost
{
    /// <summary>注册一个窗口（等价于 <c>WindowSystem.AddWindow</c>）。</summary>
    void Add(Window window);

    /// <summary>把这一帧的窗口都画出来。它是 <c>IUiBuilder.Draw</c> 的订阅点。</summary>
    void Draw();

    /// <summary>摘掉全部窗口（释放路径）。</summary>
    void RemoveAll();
}
