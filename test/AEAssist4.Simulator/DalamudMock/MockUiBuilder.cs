using Dalamud.Interface;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.FontIdentifier;
using Dalamud.Bindings.ImGui;

namespace AEAssist4.Simulator.DalamudMock;

// IUiBuilder 的模拟实现（暴露 Simulator 窗口句柄）。
public class MockUiBuilder : IUiBuilder
{
    public event Action? Draw;
    public event Action? OpenConfigUi;
    public event Action? OpenMainUi;
    public event Action? HideUi;
    public event Action? ShowUi;
    public event Action? ResizeBuffers;
    public event Action? DefaultFontChanged;
    public event Action? DefaultStyleChanged;
    public event Action? DefaultGlobalScaleChanged;

    public bool CutsceneActive => false;
    public IFontHandle DefaultFontHandle => null!;
    public IFontSpec DefaultFontSpec => null!;
    public IntPtr DeviceHandle => IntPtr.Zero;
    public bool DisableAutomaticUiHide { get; set; }
    public bool DisableCutsceneUiHide { get; set; }
    public bool DisableGposeUiHide { get; set; }
    public bool DisableUserUiHide { get; set; }
    public IFontAtlas FontAtlas => null!;
    public ImFontPtr FontDefault => default;
    public float FontDefaultSizePt => 13f;
    public float FontDefaultSizePx => 17f;
    public ImFontPtr FontIcon => default;
    public ImFontPtr FontIconFixedWidth => default;
    public ImFontPtr FontMono => default;
    public ulong FrameCount => 0;
    public IFontHandle IconFontFixedWidthHandle => null!;
    public IFontHandle IconFontHandle => null!;
    public IFontHandle MonoFontHandle => null!;
    public bool OverrideGameCursor { get; set; }
    public bool PluginUISoundEffectsEnabled => false;
    public bool ShouldModifyUi => false;
    public bool ShouldUseReducedMotion => false;
    public bool UiPrepared => true;
    public IntPtr WindowHandlePtr { get; private set; }

    public void SetWindowHandle(IntPtr windowHandle)
    {
        WindowHandlePtr = windowHandle;
    }

    public void NotifyDraw() => Draw?.Invoke();
    public void NotifyOpenConfigUi() => OpenConfigUi?.Invoke();
    public void NotifyOpenMainUi() => OpenMainUi?.Invoke();

    // 当前挂在 `IUiBuilder.Draw` 上的订阅者数量，以及"某个具体的处理器在不在表上"。
    // 它们是"一次 `NotifyDraw()` 会画到哪些东西"的**唯一可断言面**：无头进程里没有 ImGui context，
    // 真去 invoke 一次就是进程级访问违例（`WindowSystem.Draw` 第一句就碰 ImGui），所以只能问订阅表本身。
    // `GetInvocationList()` 每次调用都新分配一个数组，所以这两个成员**只给测试用**，不进每帧路径。
    public int DrawSubscriberCount => Draw?.GetInvocationList().Length ?? 0;

    public bool HasDrawSubscriber(Delegate handler)
        => Draw?.GetInvocationList().Any(candidate => candidate.Equals(handler)) ?? false;

    public IFontAtlas CreateFontAtlas(FontAtlasAutoRebuildMode autoRebuildMode, bool isGlobalScaled = true, string? debugName = null) => throw new NotImplementedException();
    public Dalamud.Interface.UldWrapper LoadUld(string uldPath) => throw new NotImplementedException();
    public Task<T> RunWhenUiPrepared<T>(Func<T> func, bool runInFrameworkThread) => Task.FromResult(func());
    public Task<T> RunWhenUiPrepared<T>(Func<Task<T>> func, bool runInFrameworkThread) => func();
    public Task WaitForUi() => Task.CompletedTask;
}
