using System.Numerics;
using System.Reflection;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Plugin.Services;
using Lumina.Data.Files;

namespace AEAssist4.Simulator.DalamudMock;

// ITextureProvider 的模拟实现：仅 GetFromFile* 一族返回一个空共享纹理（`GetWrapOrEmpty` 给 0×0 的空白纹理，
// 让真实 `MemApiTextures.GetIcon` 跑得通），其余成员抛 NotImplementedException——模拟环境里没有创建/改造纹理的能力，
// 那是业务路径不该走到的方向。
public class MockTextureProvider : ITextureProvider
{
    public IntPtr ConvertToKernelTexture(IDalamudTextureWrap wrap, bool leaveWrapOpen) => IntPtr.Zero;

    public IDrawListTextureWrap CreateDrawListTexture(string? debugName = null) => throw new NotImplementedException();
    public IDalamudTextureWrap CreateEmpty(RawImageSpecification specs, bool cpuRead, bool cpuWrite, string? debugName) => throw new NotImplementedException();

    public Task<IDalamudTextureWrap> CreateFromClipboardAsync(string? debugName, CancellationToken cancellationToken) => throw new NotImplementedException();
    public Task<IDalamudTextureWrap> CreateFromExistingTextureAsync(IDalamudTextureWrap wrap, TextureModificationArgs args, bool leaveWrapOpen, string? debugName, CancellationToken cancellationToken) => throw new NotImplementedException();
    public Task<IDalamudTextureWrap> CreateFromImageAsync(ReadOnlyMemory<byte> bytes, string? debugName, CancellationToken cancellationToken) => throw new NotImplementedException();
    public Task<IDalamudTextureWrap> CreateFromImageAsync(Stream stream, bool leaveOpen, string? debugName, CancellationToken cancellationToken) => throw new NotImplementedException();
    public Task<IDalamudTextureWrap> CreateFromImGuiViewportAsync(ImGuiViewportTextureArgs args, string? debugName, CancellationToken cancellationToken) => throw new NotImplementedException();
    public IDalamudTextureWrap CreateFromRaw(RawImageSpecification specs, ReadOnlySpan<byte> bytes, string? debugName) => throw new NotImplementedException();
    public Task<IDalamudTextureWrap> CreateFromRawAsync(RawImageSpecification specs, ReadOnlyMemory<byte> bytes, string? debugName, CancellationToken cancellationToken) => throw new NotImplementedException();
    public Task<IDalamudTextureWrap> CreateFromRawAsync(RawImageSpecification specs, Stream stream, bool leaveOpen, string? debugName, CancellationToken cancellationToken) => throw new NotImplementedException();
    public IDalamudTextureWrap CreateFromTexFile(TexFile file) => throw new NotImplementedException();
    public Task<IDalamudTextureWrap> CreateFromTexFileAsync(TexFile file, string? debugName, CancellationToken cancellationToken) => throw new NotImplementedException();
    public IDalamudTextureWrap CreateTextureFromSeString(ReadOnlySpan<byte> text, scoped in Dalamud.Interface.ImGuiSeStringRenderer.SeStringDrawParams drawParams, string? debugName) => throw new NotImplementedException();

    public ISharedImmediateTexture GetFromFile(string path) => new MockSharedTexture();
    public ISharedImmediateTexture GetFromFile(FileInfo file) => new MockSharedTexture();
    public ISharedImmediateTexture GetFromFileAbsolute(string fullPath) => new MockSharedTexture();
    public ISharedImmediateTexture GetFromGame(string path) => new MockSharedTexture();
    public ISharedImmediateTexture GetFromGameIcon(in GameIconLookup lookup) => new MockSharedTexture();
    public ISharedImmediateTexture GetFromManifestResource(Assembly assembly, string name) => new MockSharedTexture();

    public string GetIconPath(in GameIconLookup lookup) => "";
    public IEnumerable<IBitmapCodecInfo> GetSupportedImageDecoderInfos() => [];
    public bool HasClipboardImage() => false;
    public bool IsDxgiFormatSupported(int dxgiFormat) => false;
    public bool IsDxgiFormatSupportedForCreateFromExistingTextureAsync(int dxgiFormat) => false;

    public bool TryGetFromGameIcon(in GameIconLookup lookup, out ISharedImmediateTexture texture)
    { texture = new MockSharedTexture(); return true; }
    public bool TryGetIconPath(in GameIconLookup lookup, out string path)
    { path = ""; return false; }

    private class MockSharedTexture : ISharedImmediateTexture
    {
        // 以前这里抛 `NotImplementedException`，于是真实 `MemApiTextures.GetIcon`（`MemApiTextures.cs:21`）
        // 在模拟环境下必然炸。改成给一张 0×0 的空白纹理：它形状正确、语义诚实——
        // `Width`/`Height` 都是 0、句柄是空纹理，调用方看不出"有图"（与假的图标 id 返回 0 同一套做法），
        // 却让真实适配器跑得通。要真的画出来得有一份贴图数据，那是模拟环境没有的东西。
        public IDalamudTextureWrap GetWrapOrEmpty() => MockTextureWrap.Instance;
        public IDalamudTextureWrap? GetWrapOrDefault(IDalamudTextureWrap? existingWrap) => existingWrap;
        public bool TryGetWrap(out IDalamudTextureWrap wrap, out Exception? exception)
        { wrap = MockTextureWrap.Instance; exception = null; return false; }
        public Task<IDalamudTextureWrap> RentAsync(CancellationToken cancellationToken) => Task.FromResult<IDalamudTextureWrap>(MockTextureWrap.Instance);
    }

    // 空白纹理：0×0、空句柄。它是"没有图"的形状正确表达。
    private sealed class MockTextureWrap : IDalamudTextureWrap
    {
        public static MockTextureWrap Instance { get; } = new();

        public ImTextureID Handle => default;
        public int Width => 0;
        public int Height => 0;
        public Vector2 Size => Vector2.Zero;

        public IDalamudTextureWrap CreateWrapSharingLowLevelResource() => this;
        public void Dispose() { }
    }
}
