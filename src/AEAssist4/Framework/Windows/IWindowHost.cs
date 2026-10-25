using Dalamud.Interface.Windowing;

namespace AEAssist4.Framework.Windows;

// 窗口壳的宿主：**注册了哪些窗口**与**这一帧把它们画一遍**这两件事。
//
// 为什么它是一层接口而不是让 `CoreEntry` 直接拿 `WindowSystem`：`WindowSystem.Draw()` 会去问
// Dalamud 自己的服务容器（`Service<DalamudConfiguration>.GetNullable(ExceptionPropagationMode)`），
// 而在 Dalamud 进程之外那个调用**永久阻塞**——实测 5 秒不返回、在模拟器里表现为第一帧就停住，
// 没有异常也没有日志（`Service<T>` 是 internal，宿主外连"它抛什么"都问不出来）。
// 所以"窗口壳怎么画"必须是可替换的；模拟器给的就是一份能跑的替身（`MockWindowHost`）。
//
// 生产实现是 `DalamudWindowHost`——薄薄一层包住 `WindowSystem`，真机上的行为一个字没变。
internal interface IWindowHost
{
    /// <summary>注册一个窗口（等价于 <c>WindowSystem.AddWindow</c>）。</summary>
    void Add(Window window);

    /// <summary>把这一帧的窗口都画出来。它是 <c>IUiBuilder.Draw</c> 的订阅点。</summary>
    void Draw();

    /// <summary>摘掉全部窗口（释放路径）。</summary>
    void RemoveAll();
}
