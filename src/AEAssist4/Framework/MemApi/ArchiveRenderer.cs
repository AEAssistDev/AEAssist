using System.Numerics;
using System.Runtime.InteropServices;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Log;
using Dalamud.Interface;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.DirectX.DirectX;

namespace AEAssist4.Framework.MemApi;

// 独立的离屏 D3D11 计算管线。游戏只提交一份恢复原状态的命令列表，不映射游戏画面。
[Service(typeof(IArchiveRenderer))]
internal sealed unsafe class ArchiveRenderer(IUiBuilder ui, IMemApiIcon icons) : IArchiveRenderer, IDisposable
{
    private const int Width = 1128, Height = 648;
    private ID3D11Device* _device;
    private ID3D11DeviceContext* _immediate;
    private ID3D11DeviceContext* _context;
    private ID3D11ComputeShader* _shader;
    private ID3D11Texture2D* _color;
    private ID3D11Texture2D* _readback;
    private ID3D11ShaderResourceView* _srv;
    private ID3D11UnorderedAccessView* _uav;
    private ID3D11Buffer* _params;
    private readonly IArchivePreview? _preview = icons as IArchivePreview;
    private nint _deviceHandle;
    private bool _failed;
    private bool _pending;

    private static void Check(HRESULT hr) => Marshal.ThrowExceptionForHR(hr.Value);

    private void Initialize()
    {
        ID3D11Device* device = null;
        if (_preview != null)
        {
            var hr = D3D11CreateDevice(null, D3D_DRIVER_TYPE.D3D_DRIVER_TYPE_HARDWARE, default, 0,
                null, 0, 7, &device, null, null);
            if (hr.Value < 0)
                Check(D3D11CreateDevice(null, D3D_DRIVER_TYPE.D3D_DRIVER_TYPE_WARP, default, 0,
                    null, 0, 7, &device, null, null));
        }
        else
        {
            _deviceHandle = ui.DeviceHandle;
            var unknown = (IUnknown*)_deviceHandle;
            if (unknown == null)
                throw new InvalidOperationException("D3D device unavailable");
            var iid = typeof(ID3D11Device).GUID;
            Check(unknown->QueryInterface(&iid, (void**)&device));
        }
        _device = device;
        fixed (ID3D11DeviceContext** ptr = &_immediate)
            device->GetImmediateContext(ptr);
        fixed (ID3D11DeviceContext** ptr = &_context)
            Check(device->CreateDeferredContext(0, ptr));
        using var stream = typeof(ArchiveRenderer).Assembly.GetManifestResourceStream("AEAssist4.Archive.cso")
            ?? throw new InvalidOperationException("Missing archive shader");
        var data = new byte[stream.Length];
        stream.ReadExactly(data);
        fixed (byte* code = data)
        fixed (ID3D11ComputeShader** ptr = &_shader)
            Check(device->CreateComputeShader(code, (nuint)data.Length, null, ptr));
        var desc = new D3D11_TEXTURE2D_DESC
        {
            Width = Width, Height = Height, ArraySize = 1, MipLevels = 1,
            Format = DXGI_FORMAT.DXGI_FORMAT_R8G8B8A8_UNORM,
            SampleDesc = new DXGI_SAMPLE_DESC { Count = 1 },
            BindFlags = (uint)(D3D11_BIND_FLAG.D3D11_BIND_SHADER_RESOURCE | D3D11_BIND_FLAG.D3D11_BIND_UNORDERED_ACCESS)
        };
        fixed (ID3D11Texture2D** ptr = &_color)
            Check(device->CreateTexture2D(&desc, null, ptr));
        fixed (ID3D11ShaderResourceView** ptr = &_srv)
            Check(device->CreateShaderResourceView((ID3D11Resource*)_color, null, ptr));
        fixed (ID3D11UnorderedAccessView** ptr = &_uav)
            Check(device->CreateUnorderedAccessView((ID3D11Resource*)_color, null, ptr));
        {
            desc.Usage = D3D11_USAGE.D3D11_USAGE_STAGING;
            desc.BindFlags = 0;
            desc.CPUAccessFlags = (uint)D3D11_CPU_ACCESS_FLAG.D3D11_CPU_ACCESS_READ;
            fixed (ID3D11Texture2D** ptr = &_readback)
                Check(device->CreateTexture2D(&desc, null, ptr));
        }
        var buffer = new D3D11_BUFFER_DESC { ByteWidth = 16 * 32, BindFlags = (uint)D3D11_BIND_FLAG.D3D11_BIND_CONSTANT_BUFFER };
        fixed (ID3D11Buffer** ptr = &_params)
            Check(device->CreateBuffer(&buffer, null, ptr));
    }

    public nint Render(ReadOnlySpan<Vector4> parameters) => RenderCore(parameters, default);

    public bool RenderPixels(ReadOnlySpan<Vector4> parameters, Span<uint> pixels)
    {
        if (pixels.Length != Width * Height) throw new ArgumentException(nameof(pixels));
        return RenderCore(parameters, pixels) != 0;
    }

    private nint RenderCore(ReadOnlySpan<Vector4> parameters, Span<uint> pixels)
    {
        if (_failed || parameters.Length != 32)
            return 0;
        try
        {
            if (_preview == null && _device != null && ui.DeviceHandle != _deviceHandle)
                ReleaseResources();
            if (_device == null)
                Initialize();
            var ready = false;
            if (!pixels.IsEmpty && _pending)
            {
                D3D11_MAPPED_SUBRESOURCE last;
                var hr = _immediate->Map((ID3D11Resource*)_readback, 0, D3D11_MAP.D3D11_MAP_READ,
                    _preview == null ? 0x100000u : 0, &last); // D3D11_MAP_FLAG_DO_NOT_WAIT
                if (hr.Value == unchecked((int)0x887A000A)) return 0; // DXGI_ERROR_WAS_STILL_DRAWING
                Check(hr);
                try
                {
                    for (int y = 0; y < Height; y++)
                        new ReadOnlySpan<uint>((byte*)last.pData + y * last.RowPitch, Width).CopyTo(pixels.Slice(y * Width, Width));
                }
                finally { _immediate->Unmap((ID3D11Resource*)_readback, 0); }
                ready = true;
            }
            var target = _uav;
            var uniforms = _params;
            fixed (Vector4* input = parameters)
                _context->UpdateSubresource((ID3D11Resource*)uniforms, 0, null, input, 0, 0);
            _context->CSSetShader(_shader, null, 0);
            _context->CSSetConstantBuffers(0, 1, &uniforms);
            _context->CSSetUnorderedAccessViews(0, 1, &target, null);
            _context->Dispatch((Width + 7) / 8, (Height + 7) / 8, 1);
            ID3D11CommandList* commands = null;
            Check(_context->FinishCommandList(0, &commands));
            try { _immediate->ExecuteCommandList(commands, 1); }
            finally { commands->Release(); }
            if (!pixels.IsEmpty)
            {
                _immediate->CopyResource((ID3D11Resource*)_readback, (ID3D11Resource*)_color);
                _pending = true;
                return ready ? 1 : 0;
            }
            if (_preview == null)
                return (nint)_srv;

            _immediate->CopyResource((ID3D11Resource*)_readback, (ID3D11Resource*)_color);
            D3D11_MAPPED_SUBRESOURCE map;
            Check(_immediate->Map((ID3D11Resource*)_readback, 0, D3D11_MAP.D3D11_MAP_READ, 0, &map));
            try { return _preview.Upload(Width, Height, (int)map.RowPitch, (nint)map.pData); }
            finally { _immediate->Unmap((ID3D11Resource*)_readback, 0); }
        }
        catch (Exception ex)
        {
            ReleaseResources();
            _failed = true;
            CoreLogger.Warning($"Archive GPU renderer unavailable: {ex.Message}");
            if (_preview != null)
                throw;
            return 0;
        }
    }

    public void OnWindowClosed() => _pending = _failed = false;

    public void Dispose() => ReleaseResources();

    private void ReleaseResources()
    {
        _pending = false;
        _deviceHandle = 0;
        if (_shader != null) { _shader->Release(); _shader = null; }
        _preview?.ReleasePreview();
        if (_context != null) { _context->Release(); _context = null; }
        if (_params != null) { _params->Release(); _params = null; }
        if (_srv != null) { _srv->Release(); _srv = null; }
        if (_uav != null) { _uav->Release(); _uav = null; }
        if (_readback != null) { _readback->Release(); _readback = null; }
        if (_color != null) { _color->Release(); _color = null; }
        if (_immediate != null) { _immediate->Release(); _immediate = null; }
        if (_device != null) { _device->Release(); _device = null; }
    }
}
