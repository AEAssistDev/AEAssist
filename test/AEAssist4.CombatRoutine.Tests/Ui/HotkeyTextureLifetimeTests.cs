using System.Numerics;
using System.Reflection;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Config;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Windows;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures.TextureWraps;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 模拟共享纹理逐帧加载、替换与失效，验证 UI 不复用上一帧借出的句柄；不调用原生 ImGui。
public sealed class HotkeyTextureLifetimeTests
{
    [Theory]
    [InlineData("file")]
    [InlineData("icon")]
    [InlineData("action")]
    public async Task HotkeySettingsReacquireTexturesWithoutChangingTheSession(string source)
    {
        using var directory = new TemporaryDirectory();
        var hotkey = Hotkey(source);
        await using var session = new RotationUiService().CreateSession(
            new(new("package"), new("rotation")), PackageSessionKey.Create("texture-lifetime"),
            directory.Path, new([], [], [hotkey]), new HashSet<string> { "fire" });
        var icons = new FrameIcons();
        var panel = new RotationPanel(null!, null!, null!, new Configuration(), null!, new HotkeyCapture(), icons);

        AssertFrameLifetime(icons, () => panel.ResolveHotkeyIcon(session, hotkey));
        AssertRequest(source, icons.LastRequest);
    }

    [Theory]
    [InlineData("file")]
    [InlineData("icon")]
    [InlineData("action")]
    public void OverlayReacquiresTexturesWithoutRebuildingItsItems(string source)
    {
        var hotkey = Hotkey(source);
        var item = new RotationOverlayRenderer.OverlayItem(
            hotkey.Key, OverlayItemRenderKind.Action, hotkey.LabelKey, hotkey.Binding, isHotkey: true)
        {
            IconFile = hotkey.IconFile,
            IconId = hotkey.IconId,
            IconActionId = hotkey.IconActionId,
            ActionId = hotkey.IconActionId,
        };
        var icons = new FrameIcons();
        var overlay = new RotationOverlayRenderer(null!, null!, null!, icons, null!);

        AssertFrameLifetime(icons, () => overlay.ResolveIcon(item));
        AssertRequest(source, icons.LastRequest);
    }

    [Theory]
    [InlineData(true, false, "iconframe.png")]
    [InlineData(false, false, "icona_frame_disabled.png")]
    [InlineData(true, true, "activeaction.png")]
    [InlineData(false, true, "activeaction.png")]
    public void FramesRecoverAfterLoadingOrEviction(bool enabled, bool active, string fileName)
    {
        var icons = new FrameIcons();
        var skin = new HotkeyIconSkin(icons);

        AssertFrameLifetime(icons, () => skin.Frame(enabled, active));
        Assert.Equal(fileName, Path.GetFileName(icons.LastRequest));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void ChargePipsRecoverAfterLoadingOrEviction(int charges)
    {
        var icons = new FrameIcons();
        var skin = new HotkeyIconSkin(icons);

        AssertFrameLifetime(icons, () => skin.ChargePip(charges));
        Assert.Equal($"Charge{charges}.png", Path.GetFileName(icons.LastRequest));
    }

    [Fact]
    public void UnsupportedChargeCountsDoNotRequestTextures()
    {
        var icons = new FrameIcons();
        var skin = new HotkeyIconSkin(icons);

        Assert.Null(skin.ChargePip(-1));
        Assert.Null(skin.ChargePip(4));
        Assert.Null(icons.LastRequest);
    }

    [Fact]
    public void EveryRenderingPathReacquiresItsFrameTextures()
    {
        // 无头进程不能画真 UI；用 IL 验证上述生命周期判据确实接在每帧绘制入口上。
        AssertCalls(typeof(RotationPanel), "DrawHotkeyPage", "ResolveHotkeyIcon");
        AssertCalls(typeof(RotationOverlayRenderer), "MeasureItem", "ResolveIcon");
        AssertCalls(typeof(RotationOverlayRenderer), "DrawHotkey", "ResolveIcon");
        AssertCalls(typeof(HotkeyIconSkin), "Draw", "Frame");
        AssertCalls(typeof(RotationOverlayRenderer), "DrawHotkeyStatus", "ChargePip", typeof(HotkeyIconSkin));
    }

    private static RotationHotkey Hotkey(string source)
        => new("fire", "demo.fire", new(VirtualKeys.VK_J), new(BindingKind.Command, "fire"))
        {
            IconFile = source == "file" ? "test.png" : null,
            IconId = source == "icon" ? 123u : 0u,
            IconActionId = source == "action" ? 3559u : 0u,
        };

    private static void AssertRequest(string source, string? request)
    {
        if (source == "file")
            Assert.Equal("test.png", Path.GetFileName(request));
        else
            Assert.Equal(source == "icon" ? "icon:123" : "action:3559", request);
    }

    private static void AssertFrameLifetime(FrameIcons icons, Func<ImTextureID?> resolve)
    {
        // 首次加载为空，之后两帧的底层资源不同；模拟切页后纹理被回收，再次打开时重新加载。
        foreach (int? handle in new int?[] { null, 101, 102, null, 103 })
        {
            icons.NextFrame(handle);
            Assert.Equal(handle is { } value ? new ImTextureID((nint)value) : (ImTextureID?)null, resolve());
        }
    }

    private static void AssertCalls(Type owner, string caller, string callee, Type? target = null)
    {
        var method = owner.GetMethod(caller, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(method);
        Assert.Contains(IlReferenceScan.CalledMethods(method),
            call => call.DeclaringType == (target ?? owner) && call.Name == callee);
    }

    // 每个绘制帧重新借出 wrap，旧 wrap 在下一帧即失效；调用方没有纹理所有权。
    private sealed class FrameIcons : IMemApiIcon
    {
        public int Frame { get; private set; }
        public string? LastRequest { get; private set; }
        private IDalamudTextureWrap? _texture;

        public void NextFrame(int? handle)
        {
            Frame++;
            _texture = handle is { } value ? new FrameWrap(this, Frame, value) : null;
        }

        public bool GetActionTexture(uint spellId, out IDalamudTextureWrap? textureWrap)
            => Get($"action:{spellId}", out textureWrap);

        public bool GetIconTexture(int iconId, out IDalamudTextureWrap? textureWrap, bool hq = true)
            => Get($"icon:{iconId}", out textureWrap);

        public bool TryGetTexture(string path, out IDalamudTextureWrap? textureWrap)
            => Get(path, out textureWrap);

        public uint GetJobIconIdByJob(byte jobId) => 0;
        public int GetPotionIconId(uint itemId) => 0;

        private bool Get(string request, out IDalamudTextureWrap? textureWrap)
        {
            LastRequest = request;
            textureWrap = _texture;
            return textureWrap is not null;
        }
    }

    // 假句柄仅供比较，不提交给渲染器；读过期 wrap 或释放共享纹理都会使测试失败。
    private sealed class FrameWrap(FrameIcons owner, int frame, int handle) : IDalamudTextureWrap
    {
        public ImTextureID Handle => owner.Frame == frame
            ? new ImTextureID((nint)handle)
            : throw new InvalidOperationException("Texture belongs to an earlier draw frame.");
        public int Width => 40;
        public int Height => 40;
        public Vector2 Size => new(Width, Height);
        public IDalamudTextureWrap CreateWrapSharingLowLevelResource()
            => throw new InvalidOperationException("Frame textures must be reacquired before drawing.");
        public void Dispose() => throw new InvalidOperationException("Borrowed textures are not owned by the renderer.");
    }
}
