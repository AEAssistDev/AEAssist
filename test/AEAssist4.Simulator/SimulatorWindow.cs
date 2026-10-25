using System.Drawing;
using System.Diagnostics;
using AEAssist4;
using AEAssist4.CombatRoutine;
using AEAssist4.Framework.Log;
using AEAssist4.Framework.Modules;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Windows;
using AEAssist4.Simulator.DalamudMock;
using AEAssist4.Simulator.Rendering;
using AEAssist4.Simulation;
using Dalamud.Bindings.ImGui;
using Microsoft.Extensions.DependencyInjection;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;
using OpenTK.Windowing.GraphicsLibraryFramework;
using OpenTK.Mathematics;
// Disambiguate from System.Windows.Forms.Keys brought in by UseWindowsForms.
using Keys = OpenTK.Windowing.GraphicsLibraryFramework.Keys;
using AEAssist4.CombatRoutine.Ui;

namespace AEAssist4.Simulator;

// 模拟器主窗口：OpenTK GameWindow + 手写 OpenGL3 ImGui 后端，每帧驱动 MockFramework 与 ImGui 渲染。
public class SimulatorWindow : GameWindow
{
    private ImGuiRenderer _imGuiRenderer = null!;
    private IDisposable? _coreEntry;
    private ModuleManager? _moduleManager;
    private ConfigWindow? _configWindow;
    private MockDalamudHost _host = null!;
    private BardScenarioController _bardScenarios = null!;
    // 模拟器的键盘面板：`MockKeyState` 的鼠标侧驱动点（见 `MockKeyboardPanel`）。
    private MockKeyboardPanel _keyboardPanel = null!;
    private readonly HashSet<Keys> _pressedKeys = new();
    private int _frameCount;
    private readonly bool _smokeMode;
    private readonly bool _bardSmokeMode;
    // combat smoke 自己一条路：它验的是"战斗模块的 ACR 面板画得出来"，
    // 和 bard smoke 跑的那批战斗场景没有重叠。
    private readonly bool _combatSmokeMode;
    // `--combat-run` 第三条路：跑满 120 秒模拟时间再断一组不变量。三者互斥由 `Program.ParseMode` 保证。
    private readonly bool _combatRunMode;
    // `--level=N` 的等级覆盖，Attach 之前交给控制器。
    private readonly byte? _levelOverride;
    // `--skill-speed=N` 的满级技能速度覆盖（null = 2500ms 基准）。
    private readonly uint? _skillSpeedOverride;
    // `--spell-speed=N` 的满级咏唱速度覆盖（null = 不缩放读条）。
    private readonly uint? _spellSpeedOverride;
    // `--crit=N` / `--dh=N` / `--det=N` 的满级面板副属性覆盖（null = 裸装基准 420/420/440）。
    private readonly uint? _criticalHitOverride;
    private readonly uint? _directHitOverride;
    // `--schedule=free|demo|immune`：给 `--combat-run` 那一场装一条时间轴（null = 木桩 120 秒）。
    // 带时间轴时跑长由 `FightSchedules.DurationFor` 定，且**不验**那组 120 秒木桩断言。
    private readonly FightSchedule? _schedule;
    private readonly uint? _determinationOverride;
    private CombatSmokeCheck? _combatSmoke;
    private CombatRunCheck? _combatRun;
    private RotationManager? _rotationManager;
    // `--bard-smoke` 的场景遍历 + 起手前置检查。遍历搬进那个类是为了让"没有包必须失败"离开窗口可测。
    private BardSmokeCheck? _bardSmoke;
    public bool SmokeSucceeded { get; private set; }

    // Logo texture loaded from Resources/AE2Logo.png, shown at the top of the left panel.
    private int _logoTexture;
    private int _logoWidth;
    private int _logoHeight;

    // `level` 是 `--level=N` 打进来的玩家等级覆盖（null = 沿用世界默认的 90 级）。它交给
    // `BardScenarioController`，由后者在每次切场景（`Reset()` 之后）重新施加。
    // `mode` 是三种无人值守模式之一（互斥已由 `Program.ParseMode` 保证），`None` = 交互模式。
    public SimulatorWindow(bool smokeMode = false, SimulatorMode mode = SimulatorMode.None, byte? level = null, uint? skillSpeed = null, uint? spellSpeed = null,
        uint? criticalHit = null, uint? directHit = null, uint? determination = null, FightSchedule? schedule = null)
        : base(new GameWindowSettings
        {
            UpdateFrequency = 60,
        },
        new NativeWindowSettings
        {
            ClientSize = new Vector2i(1280, 800),
            Title = "AEAssist4 Simulator",
            API = ContextAPI.OpenGL,
            APIVersion = new Version(3, 3),
            Profile = ContextProfile.Core,
            Flags = ContextFlags.ForwardCompatible,
            StartVisible = true,
            WindowBorder = WindowBorder.Resizable,
        })
    {
        _smokeMode = smokeMode;
        _bardSmokeMode = mode == SimulatorMode.BardSmoke;
        _combatSmokeMode = mode == SimulatorMode.CombatSmoke;
        _combatRunMode = mode == SimulatorMode.CombatRun;
        _levelOverride = level;
        _skillSpeedOverride = skillSpeed;
        _spellSpeedOverride = spellSpeed;
        _criticalHitOverride = criticalHit;
        _directHitOverride = directHit;
        _determinationOverride = determination;
        _schedule = schedule;
    }

    protected override void OnLoad()
    {
        try
        {
            base.OnLoad();
            VSync = VSyncMode.Off;

            CoreLogger.Info("SimulatorWindow: OnLoad starting");

            ImGui.CreateContext();
            var io = ImGui.GetIO();
            io.BackendFlags |= ImGuiBackendFlags.HasMouseCursors;
            io.ConfigFlags |= ImGuiConfigFlags.NavEnableKeyboard;

            _imGuiRenderer = new ImGuiRenderer();
            _imGuiRenderer.Initialize(Size, FramebufferSize);
            CoreLogger.Info("SimulatorWindow: ImGuiRenderer initialized");

            _bardScenarios = new BardScenarioController();
            // Attach 之前设好：控制器在每次 `ApplyScenarioToWorld` 里重新施加它。
            _bardScenarios.SetLevelOverride(_levelOverride);
            _bardScenarios.SetSkillSpeed(_skillSpeedOverride);
            _bardScenarios.SetSpellSpeed(_spellSpeedOverride);
            _bardScenarios.SetCombatStats(_criticalHitOverride, _directHitOverride, _determinationOverride);
            _host = new MockDalamudHost(_bardScenarios.World);
            _host.MockUiBuilder.SetWindowHandle(GetSimulatorWindowHandle());
            var services = new ServiceCollection();
            services.AddSingleton<IDalamudHost>(_host);
            _coreEntry = CoreEntry.Initialize(services, s =>
            {
                var world = _bardScenarios.World;
                // 世界的替身由容器构造，所以世界本身也得进容器——不然它们拿到的是另一个实例。
                s.AddSingleton(world);
                // 环境面与逐适配器归属只有一处出处（`SimulatorEnvironment`）：这里不写任何 ReplaceSingleton，
                // 加一项/删一项都改那张表——机械核对测试盯着"表"与"实际注册项"是否一致。
                SimulatorEnvironment.Apply(s, world);
                // 窗口壳的宿主：Dalamud 的 `WindowSystem.Draw()` 在宿主进程之外**永久阻塞**
                // （它要问 Dalamud 自己的服务容器，见 `MockWindowHost` 的类头），所以这里换掉它。
                // 换的只是"怎么画窗口"，**有哪些窗口**仍由 `CoreEntry` 一处注册（生产主窗口 + 设置窗口）。
                // 它与 `_bardScenarios` 同属"宿主侧替身"，不进 `SimulatorEnvironment` 的三张表
                // （那三张是 MemApi 适配器的账目；机械核对比对的是 `Apply` 的产出）。
                // **类型实参必须写 `IWindowHost`**：`ReplaceSingleton<T>` 按 `T` 摘除旧描述符并按 `T` 注册新实例，
                // 写成 `ReplaceSingleton(s, new MockWindowHost())` 会注册成具体类型，Core 那份 `IWindowHost`
                // 还在容器里，于是解析出来仍是一画就阻塞的 `DalamudWindowHost`。
                ReplaceSingleton<IWindowHost>(s, new MockWindowHost());
                ReplaceSingleton(s, _bardScenarios);
            });
            _moduleManager = App.Resolve<ModuleManager>();
            // 设置窗口由窗口壳宿主画（`IUiBuilder.Draw` 那条单一订阅路径），这里只留一份引用：
            // 调试面板那个勾选框改的是它的 `IsOpen`。默认打开，与手画时代的行为一致。
            _configWindow = App.Resolve<ConfigWindow>();
            _configWindow.IsOpen = true;
            _keyboardPanel = new MockKeyboardPanel(_host.MockKeyState);
            // RotationManager 留一份引用：combat smoke 要靠它读加载态、走切换。
            _rotationManager = App.Resolve<RotationManager>();
            _bardScenarios.Attach(_rotationManager, App.Resolve<IRotationUiService>(), App.Resolve<IBindingDispatcher>());
            // `--bard-smoke` 的场景遍历与它的前置检查（缺包必须非零退出）都在 `BardSmokeCheck` 里：
            // 判定只读加载状态，跟窗口无关，所以那一半要能离开 OpenGL 被钉住。
            if (_bardSmokeMode)
            {
                // **只在这里验一次，绝不放进每帧**：`Attach` 刚把包加载并选中，此时"一个包都没有"
                // 就是真的缺包。而全量重载的快照语义是三种（完整旧 / **空** / 完整新，见
                // `src/AEAssist4/Modules/CombatRoutine/AGENTS.md`），中间的"空"是 break-before-make 的必然代价——
                // 每帧判会撞上 `CombatReload` 场景自己触发的那次重载，把一个合法的中间态报成缺包。
                BardSmokeCheck.RequireLoadedPackages(_rotationManager!.Snapshot);
                _bardSmoke = new BardSmokeCheck();
            }
            if (_combatSmokeMode)
                _combatSmoke = new CombatSmokeCheck();
            // `--combat-run` 的驱动器：它自己在第一帧铺跑道（那时 rotation 已经选好了），
            // 之后每帧推进 100ms 模拟时间并触发一帧生产管线。帧来源构造时交进去（无窗口的调用方也走它）。
            //
            // 轨迹落点指到插件目录（`App.BaseDirectory` = `Output/<Config>/Simulator/`），与日志同一个根：
            // "跑完之后循环长什么样"是可复盘的第一手材料，而它必须在**没有窗口**的调用方那边也不存在
            // （xUnit 不落盘）——所以落点是构造参数而不是写死的路径。
            if (_combatRunMode)
                _combatRun = new CombatRunCheck(_bardScenarios.World, _bardScenarios, _host.MockFramework,
                    Path.Combine(App.BaseDirectory, "combat-run-trace.csv"),
                    schedule: _schedule,
                    runLengthMs: _schedule is null ? CombatRunCheck.RunLengthMs : FightSchedules.DurationFor(_schedule),
                    // 木桩（含显式 `--schedule=free`）走原来那组断言；真有窗口才换成账单。
                    verify: _schedule is null || _schedule.Segments.Count == 0);
            CoreLogger.Info("SimulatorWindow: CoreEntry initialized");

            LoadLogo();

            GL.ClearColor(0.1f, 0.1f, 0.15f, 1.0f);
            CoreLogger.Info("SimulatorWindow: OnLoad complete");
        }
        catch (Exception ex)
        {
            CoreLogger.Error($"SimulatorWindow OnLoad FAILED: {ex}");
            throw;
        }
    }

    protected override void OnUpdateFrame(FrameEventArgs args)
    {
        base.OnUpdateFrame(args);
        try
        {
            // `--combat-run` 模式下**这里不触发**：这一步的两次求值（`update` 相位与 `render` 相位）
            // 归 `CombatRunCheck` 一处所有（见它的 `ObserveAndAdvance`）。窗口在这里再触发一次，
            // "一步求值几次"就又变成了窗口循环 update:render 比值的函数——那是本任务要收掉的东西。
            // 另两条 smoke 与交互模式照旧（它们的形状没变）。
            if (!_combatRunMode)
                _host?.MockFramework.TriggerFrame();
            _bardScenarios?.ProcessInteraction();
        }
        catch (Exception ex)
        {
            CoreLogger.Error($"OnUpdateFrame error: {ex.Message}");
        }
    }

    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);
        foreach (var c in e.AsString)
        {
            if (c >= 32)
                _imGuiRenderer.AddInputCharacter(c);
        }
    }

    protected override void OnKeyDown(KeyboardKeyEventArgs e)
    {
        base.OnKeyDown(e);
        _pressedKeys.Add(e.Key);
        var imKey = MapKey(e.Key);
        if (imKey != ImGuiKey.None)
            _imGuiRenderer.UpdateKey(imKey, true);
    }

    protected override void OnKeyUp(KeyboardKeyEventArgs e)
    {
        base.OnKeyUp(e);
        _pressedKeys.Remove(e.Key);
        var imKey = MapKey(e.Key);
        if (imKey != ImGuiKey.None)
            _imGuiRenderer.UpdateKey(imKey, false);
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        ImGui.GetIO().MouseDown[(int)e.Button] = true;
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        ImGui.GetIO().MouseDown[(int)e.Button] = false;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        ImGui.GetIO().MouseWheel = e.OffsetY;
    }

    protected override void OnResize(ResizeEventArgs e)
    {
        base.OnResize(e);
        _imGuiRenderer?.UpdateDisplaySize(Size, FramebufferSize);
    }

    protected override void OnRenderFrame(FrameEventArgs args)
    {
        base.OnRenderFrame(args);
        _frameCount++;

        try
        {
            var mousePos = MousePosition;
            var mouseDown = new bool[5];
            for (var i = 0; i < 5; i++)
                mouseDown[i] = MouseState.IsButtonDown((MouseButton)i);

            _imGuiRenderer.UpdateInput(
                Size, FramebufferSize, mousePos, mouseDown, MouseState.ScrollDelta.Y,
                _pressedKeys.Contains(Keys.LeftControl) || _pressedKeys.Contains(Keys.RightControl),
                _pressedKeys.Contains(Keys.LeftShift) || _pressedKeys.Contains(Keys.RightShift),
                _pressedKeys.Contains(Keys.LeftAlt) || _pressedKeys.Contains(Keys.RightAlt),
                false
            );

            ImGui.NewFrame();

            // **单一订阅路径**：生产窗口（主窗口 + 设置窗口，由 `WindowSystem` 画）与浮层窗格
            // 都挂在 `IUiBuilder.Draw` 上（`CoreEntry` 构造里那两行 `+=`），所以这里只喊一声
            // `NotifyDraw()`，一次调用把这一帧该画的东西全部画完。
            //
            // **不要再在模拟器里手画 `MainWindow` / `ConfigWindow`，也不要直接调渲染器**：
            // ①同一帧会把同一批窗口画两遍——ImGui 按标签文本做 ID，两份东西撞在一起，
            // 位置也会被两份 `SetNextWindowPos` 轮流抢，界面只是"有点抖"，没有异常也没有日志；
            // ②那样一来"模拟器里看到什么"就不再等于"真机上看到什么"，而模拟器存在的全部理由
            // 就是这一条。这条接线由 `OverlaySimulatorWiringTests.TheSimulatorDrawsThroughTheSingleSubscriptionPath`
            // 的 IL 断言钉着（模拟器每帧要 ImGui context + OpenGL，无头测试碰不了这一段）。
            _host.MockUiBuilder.NotifyDraw();

            // 模拟器自己的调试面板。它**不是**生产窗口（不在 `IUiBuilder.Draw` 上、
            // `WindowSystem` 里也没有它），所以与上面那条订阅路径没有重叠。
            DrawSimulatorTools();

            ImGui.Render();

            GL.ClearColor(0.1f, 0.1f, 0.15f, 1.0f);
            GL.Clear(ClearBufferMask.ColorBufferBit);
            _imGuiRenderer.Render(FramebufferSize.X, FramebufferSize.Y);
            SwapBuffers();

            if (_frameCount == 1)
            {
                CoreLogger.Info("SimulatorWindow: First frame rendered");
                SmokeSucceeded = true;
                if (_smokeMode && !_bardSmokeMode && !_combatSmokeMode && !_combatRunMode) Close();
            }
            if (_bardSmokeMode)
            {
                // 前置检查在 `OnLoad` 里做过一次了（缺包必须当场失败，且只在那一刻判——理由见那里）。
                // 这里只走场景遍历，每个场景两步：切换场景（给世界做一次 setup）→ 把模拟时间往前推一格。
                // `!`：`_bardSmoke` 与 `_bardSmokeMode` 是一对（后者在构造期定、前者在 `OnLoad` 里随它赋值），
                // 但编译器看不见这条联系。同下面 `--combat-smoke` / `--combat-run` 两处一样的写法。
                if (_bardSmoke!.Advance(_bardScenarios))
                    Close();
            }
            if (_combatSmokeMode && _combatSmoke!.Advance(_moduleManager!, _rotationManager!))
                Close();
            // `--combat-run` 自己推进世界与生产管线（不是"每帧推一格"），跑满 120 秒模拟时间后才返回 true。
            // 异常照旧由外层 catch 转成 `OnRenderFrame error` 日志并在 smoke 下重抛（退出码非零）。
            if (_combatRunMode && _combatRun!.Advance(_host.MockFramework))
            {
                CoreLogger.Info($"--combat-run: completed ({_combatRun.Summary})");
                Close();
            }
        }
        catch (Exception ex)
        {
            CoreLogger.Error($"OnRenderFrame error (frame {_frameCount}): {ex.Message}");
            if (_smokeMode) throw;
        }
    }

    // 模拟器自己的调试面板：logo、宿主设置窗口的开关、键盘、Bard 场景、世界状态。
    //
    // 它**不是**生产窗口：`WindowSystem` 里没有它、也不在 `IUiBuilder.Draw` 上。理由是这个面板
    // 只服务于"在这台机器上把循环跑起来并看见它"，真机上没有对应物；把它塞进那条订阅路径
    // 等于往生产界面上加一个模拟器专有的窗口。
    private void DrawSimulatorTools()
    {
        if (!ImGui.Begin("Simulator##SimulatorTools"))
        {
            ImGui.End();
            return;
        }

        try
        {
            DrawLogo();
            ImGui.Separator();
            DrawKeyboard();
            ImGui.Separator();
            DrawBardScenarios();
        }
        finally
        {
            ImGui.End();
        }
    }

    // 左上角那块 logo。它是模拟器的装饰，不属于任何生产窗口，所以跟着调试面板走。
    private void DrawLogo()
    {
        if (_logoTexture == 0 || _logoWidth <= 0)
            return;
        // Fit the logo to the panel width, preserving aspect ratio.
        var panelWidth = ImGui.GetContentRegionAvail().X;
        var scale = panelWidth / _logoWidth;
        ImGui.Image(ImGuiRenderer.WrapTexture(_logoTexture), new System.Numerics.Vector2(_logoWidth * scale, _logoHeight * scale));
    }

    private void DrawKeyboard()
    {
        ImGui.TextUnformatted("Simulator keyboard");
        ImGui.TextDisabled("MockKeyState toggles - the same IKeyState instance the hotkey chain reads");
        _keyboardPanel.Draw();
    }

    private void DrawBardScenarios()
    {
        ImGui.TextUnformatted("Simulator Bard scenarios");
        // 设置窗口现在由 `WindowSystem` 画（`IUiBuilder.Draw` 那条单一订阅路径），所以这个勾选框
        // 改的是 `Window.IsOpen`——壳不在这里起了。
        if (_configWindow is not null)
        {
            var showConfig = _configWindow.IsOpen;
            if (ImGui.Checkbox("Host settings window", ref showConfig))
                _configWindow.IsOpen = showConfig;
        }
        ImGui.TextUnformatted($"Scenario: {_bardScenarios.Scenario}");
        ImGui.TextWrapped(_bardScenarios.LastOperation);
        ImGui.TextUnformatted($"Requests: {_bardScenarios.ActionRequests}; action: {_bardScenarios.LastActionId}");
        // 时间只在按下这个按钮时走——渲染帧数与模拟时间无关，这是虚拟时钟的地基。
        ImGui.TextUnformatted($"Sim time: {_bardScenarios.World.MonotonicTimeMs} ms");
        if (ImGui.Button($"Advance +{BardScenarioController.DefaultAdvanceMs}ms")) _bardScenarios.Advance();
        ImGui.SameLine();
        if (ImGui.Button("Advance +1000ms")) _bardScenarios.Advance(1_000);
        ImGui.NewLine();
        DrawWorldState();
        ImGui.NewLine();
        foreach (var scenario in Enum.GetValues<BardSimulatorScenario>())
        {
            if (ImGui.Button(scenario.ToString())) _bardScenarios.Select(scenario);
            ImGui.SameLine();
        }
        ImGui.NewLine();
    }

    // 世界的动作机制只读区。它的用处是**让技能表漏了哪一条当场可见**：表里有行的动作才打得出去，
    // 表里没有的会在下面那一行报出动作 id 与原因，而不是被一个假就绪骗过去。
    private void DrawWorldState()
    {
        var world = _bardScenarios.World;
        ImGui.TextDisabled($"World: level {world.PlayerLevel}; GCD {world.GetRemainingGCDMs():F0}/{world.GetGCDDurationMs():F0} ms; " +
                           $"anim lock {world.AnimationLock:F0} ms; declared {world.DeclaredActionCount}");
        if (world.LastActionId != 0)
            ImGui.TextUnformatted($"Last submitted: {world.LastActionId}");
        if (world.LastFailureReason is { } failure)
            ImGui.TextColored(new System.Numerics.Vector4(1, 0.6f, 0.2f, 1), $"Last failure: {world.LastFailureActionId} — {failure}");
    }

    protected override void OnUnload()
    {
        CoreLogger.Info("SimulatorWindow stopping");
        _coreEntry?.Dispose();
        _imGuiRenderer?.Dispose();
        if (_logoTexture != 0) GL.DeleteTexture(_logoTexture);
        ImGui.DestroyContext();
        base.OnUnload();
    }

    private void LoadLogo()
    {
        var logoPath = Path.Combine(AppContext.BaseDirectory, "Resources", "AE2Logo.png");
        if (!File.Exists(logoPath))
        {
            CoreLogger.Info($"SimulatorWindow: logo not found at {logoPath}");
            return;
        }

        try
        {
            using var bmp = new Bitmap(logoPath);
            _logoWidth = bmp.Width;
            _logoHeight = bmp.Height;

            // System.Drawing stores 32bpp ARGB as B,G,R,A bytes in memory, which
            // matches OpenGL's BGRA pixel format exactly.
            var rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
            var data = bmp.LockBits(rect, System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);

            _logoTexture = GL.GenTexture();
            GL.BindTexture(TextureTarget.Texture2D, _logoTexture);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
            GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba, bmp.Width, bmp.Height, 0,
                PixelFormat.Bgra, PixelType.UnsignedByte, data.Scan0);

            bmp.UnlockBits(data);
            CoreLogger.Info($"SimulatorWindow: logo loaded ({bmp.Width}x{bmp.Height})");
        }
        catch (Exception ex)
        {
            CoreLogger.Error($"SimulatorWindow: failed to load logo: {ex.Message}");
        }
    }

    private IntPtr GetSimulatorWindowHandle()
    {
        try
        {
            using var process = Process.GetCurrentProcess();
            process.Refresh();
            var handle = process.MainWindowHandle;
            CoreLogger.Info($"SimulatorWindow: native window handle 0x{handle.ToInt64():X}");
            return handle;
        }
        catch (Exception ex)
        {
            CoreLogger.Warning($"SimulatorWindow: failed to resolve native window handle: {ex.Message}");
            return IntPtr.Zero;
        }
    }

    private static ImGuiKey MapKey(Keys key) => key switch
    {
        Keys.Tab => ImGuiKey.Tab,
        Keys.Left => ImGuiKey.LeftArrow,
        Keys.Right => ImGuiKey.RightArrow,
        Keys.Up => ImGuiKey.UpArrow,
        Keys.Down => ImGuiKey.DownArrow,
        Keys.PageUp => ImGuiKey.PageUp,
        Keys.PageDown => ImGuiKey.PageDown,
        Keys.Home => ImGuiKey.Home,
        Keys.End => ImGuiKey.End,
        Keys.Insert => ImGuiKey.Insert,
        Keys.Delete => ImGuiKey.Delete,
        Keys.Backspace => ImGuiKey.Backspace,
        Keys.Space => ImGuiKey.Space,
        Keys.Enter => ImGuiKey.Enter,
        Keys.Escape => ImGuiKey.Escape,
        Keys.LeftControl => ImGuiKey.LeftCtrl,
        Keys.LeftShift => ImGuiKey.LeftShift,
        Keys.LeftAlt => ImGuiKey.LeftAlt,
        Keys.LeftSuper => ImGuiKey.LeftSuper,
        Keys.RightControl => ImGuiKey.RightCtrl,
        Keys.RightShift => ImGuiKey.RightShift,
        Keys.RightAlt => ImGuiKey.RightAlt,
        Keys.RightSuper => ImGuiKey.RightSuper,
        Keys.A => ImGuiKey.A,
        Keys.B => ImGuiKey.B,
        Keys.C => ImGuiKey.C,
        Keys.D => ImGuiKey.D,
        Keys.E => ImGuiKey.E,
        Keys.F => ImGuiKey.F,
        Keys.G => ImGuiKey.G,
        Keys.H => ImGuiKey.H,
        Keys.I => ImGuiKey.I,
        Keys.J => ImGuiKey.J,
        Keys.K => ImGuiKey.K,
        Keys.L => ImGuiKey.L,
        Keys.M => ImGuiKey.M,
        Keys.N => ImGuiKey.N,
        Keys.O => ImGuiKey.O,
        Keys.P => ImGuiKey.P,
        Keys.Q => ImGuiKey.Q,
        Keys.R => ImGuiKey.R,
        Keys.S => ImGuiKey.S,
        Keys.T => ImGuiKey.T,
        Keys.U => ImGuiKey.U,
        Keys.V => ImGuiKey.V,
        Keys.W => ImGuiKey.W,
        Keys.X => ImGuiKey.X,
        Keys.Y => ImGuiKey.Y,
        Keys.Z => ImGuiKey.Z,
        Keys.F1 => ImGuiKey.F1,
        Keys.F2 => ImGuiKey.F2,
        Keys.F3 => ImGuiKey.F3,
        Keys.F4 => ImGuiKey.F4,
        Keys.F5 => ImGuiKey.F5,
        Keys.F6 => ImGuiKey.F6,
        Keys.F7 => ImGuiKey.F7,
        Keys.F8 => ImGuiKey.F8,
        Keys.F9 => ImGuiKey.F9,
        Keys.F10 => ImGuiKey.F10,
        Keys.F11 => ImGuiKey.F11,
        Keys.F12 => ImGuiKey.F12,
        Keys.CapsLock => ImGuiKey.CapsLock,
        Keys.ScrollLock => ImGuiKey.ScrollLock,
        Keys.NumLock => ImGuiKey.NumLock,
        Keys.PrintScreen => ImGuiKey.PrintScreen,
        Keys.Pause => ImGuiKey.Pause,
        Keys.GraveAccent => ImGuiKey.GraveAccent,
        Keys.Minus => ImGuiKey.Minus,
        Keys.Equal => ImGuiKey.Equal,
        Keys.LeftBracket => ImGuiKey.LeftBracket,
        Keys.RightBracket => ImGuiKey.RightBracket,
        Keys.Semicolon => ImGuiKey.Semicolon,
        Keys.Apostrophe => ImGuiKey.Apostrophe,
        Keys.Comma => ImGuiKey.Comma,
        Keys.Period => ImGuiKey.Period,
        Keys.Slash => ImGuiKey.Slash,
        Keys.Backslash => ImGuiKey.Backslash,
        _ => ImGuiKey.None,
    };

    private static void ReplaceSingleton<TService>(IServiceCollection services, TService instance) where TService : class
    {
        for (var i = services.Count - 1; i >= 0; i--)
            if (services[i].ServiceType == typeof(TService)) services.RemoveAt(i);
        services.AddSingleton(instance);
    }
}
