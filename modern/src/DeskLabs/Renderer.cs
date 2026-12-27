using System.Numerics;
using System.Runtime.InteropServices;
using Vortice.D3DCompiler;
using Vortice.DCommon;
using Vortice.Direct2D1;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DirectWrite;
using Vortice.DXGI;
using Vortice.Mathematics;
using AlphaMode = Vortice.DCommon.AlphaMode;
using Blend = Vortice.Direct3D11.Blend;
using BlendDescription = Vortice.Direct3D11.BlendDescription;
using D3D11Map = Vortice.Direct3D11.MapMode;
using FeatureLevel = Vortice.Direct3D.FeatureLevel;
using FillMode = Vortice.Direct3D11.FillMode;
using Filter = Vortice.Direct3D11.Filter;

namespace DeskLabs;

/// <summary>Straight-alpha BGRA rows, top first.</summary>
sealed record Pixels(byte[] Bgra, int Width, int Height);

/// <summary>A picture on the graphics card.</summary>
sealed class Tex(ID3D11ShaderResourceView view, int width, int height) : IDisposable
{
    public readonly ID3D11ShaderResourceView View = view;
    public readonly int Width = width, Height = height;
    public void Dispose() => View.Dispose();
}

/// <summary>One thing to draw: an icon cut out of a sheet (<see cref="Cut"/>), or a paper or photo.</summary>
struct Drawn
{
    public Tex Tex;
    public Matrix4x4 World;
    /// <summary>Where it lies as far as its shadow goes: for a thing in the hand (<see cref="Lift"/> 1) where it will land.</summary>
    public Matrix4x4 Cast;
    /// <summary>How far up the light from there its shadow is thrown.</summary>
    public float Lift, CastFar;
    /// <summary>Alone, or at the bottom of its pile: a pile in the hand marks its landing place once.</summary>
    public bool Lowest;
    public Vector3 Half;
    public bool Cut;
    public float Hover, Glow, Fade;
    public Vector3 Edge;
    public Tex? Label;
    public float LabelAlpha;
}

/// <summary>What the scene looks like this frame.</summary>
struct View
{
    public Matrix4x4 ViewProj;
    /// <summary>How far up the walls the wallpaper goes: as much of the back wall as is seen.</summary>
    public float Reach;
    public float Shade;
    public Vector3 Eye;
    public float Dim;
    public int WallTheme;
    public Vector2 Room;
    public Vector3 Accent;
}

/// <summary>
/// Direct3D 11. A frame is the shadow map, the room and its things with 4x MSAA, then (behind an open pile or a
/// preview) the same picture blurred with the things in front drawn over it, and Direct2D for the menus on top.
/// </summary>
sealed class Renderer : IDisposable
{
    const int ShadowSize = 3072;
    const Format Hdr = Format.R11G11B10_Float;
    public const float WallHeight = 34;

    [StructLayout(LayoutKind.Sequential)]
    struct FrameData
    {
        public Matrix4x4 VP, LVP;
        public Vector3 Cam; public float Dim;
        public Vector3 Light; public float WallTheme;
        public Vector2 Screen, Room;
        public Vector3 Accent; public float WallH;
        public float Reach, Shade; public Vector2 Unused;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ObjectData { public Matrix4x4 World; public Vector4 Size, Fx, Edge; }

    readonly ID3D11Device _device;
    readonly ID3D11DeviceContext _gpu;
    readonly IDXGISwapChain1 _chain;
    readonly ID3D11VertexShader _roomVS, _cutVS, _boxVS, _shadowVS, _glowVS, _labelVS, _fullVS;
    readonly ID3D11PixelShader _roomPS, _cutPS, _boxPS, _shadowPS, _glowPS, _dropPS, _labelPS, _behindPS, _finalPS;
    readonly ID3D11Buffer _frame, _object;
    readonly ID3D11SamplerState _smooth, _edgeless, _point;
    readonly ID3D11RasterizerState _solid, _patch;
    readonly ID3D11DepthStencilState _depthOn, _depthRead, _depthOff, _depthReset;
    readonly ID3D11BlendState _coverage, _over, _premultiplied;
    readonly ID3D11DepthStencilView _shadowDsv;
    readonly ID3D11ShaderResourceView _shadowSrv;
    readonly ID2D1Factory1 _d2d = D2D1.D2D1CreateFactory<ID2D1Factory1>();
    readonly IDWriteFactory _write = DWrite.DWriteCreateFactory<IDWriteFactory>();

    ID3D11Texture2D _msaa = null!, _depth = null!, _flat = null!, _back = null!;
    ID3D11RenderTargetView _msaaRtv = null!, _backRtv = null!;
    ID3D11DepthStencilView _depthDsv = null!;
    ID3D11ShaderResourceView _flatSrv = null!;
    ID2D1Bitmap1 _overlay = null!;

    public ID2D1DeviceContext Pen { get; }
    public ID2D1Factory1 Shapes => _d2d;
    public ID2D1SolidColorBrush Ink { get; }
    public int Width { get; private set; }
    public int Height { get; private set; }

    /// <summary>The wallpaper, a blurred copy for plain walls, and the walls' own picture; a video goes before the picture.</summary>
    public Tex? Floor, FloorBlurred, Walls;
    public Video? FloorVideo, WallVideo;

    public Video Play(string file) => new(_device, _gpu, file);

    public Renderer(IntPtr hwnd, int width, int height)
    {
        if (D3D11.D3D11CreateDevice(null, DriverType.Hardware, DeviceCreationFlags.BgraSupport | DeviceCreationFlags.VideoSupport, [FeatureLevel.Level_11_0], out _device!, out _gpu!).Failure)
            D3D11.D3D11CreateDevice(null, DriverType.Hardware, DeviceCreationFlags.BgraSupport, [FeatureLevel.Level_11_0], out _device!, out _gpu!).CheckError();
        using (var shared = _device.QueryInterface<ID3D11Multithread>()) shared.SetMultithreadProtected(true);      // the video player decodes on threads of its own
        using var dxgi = _device.QueryInterface<IDXGIDevice1>();
        dxgi.MaximumFrameLatency = 1;       // what the hand does is on screen at the next refresh, not three later
        using var adapter = dxgi.GetAdapter();
        using var factory = adapter.GetParent<IDXGIFactory2>();
        _chain = factory.CreateSwapChainForHwnd(_device, hwnd, new SwapChainDescription1
        {
            Width = (uint)width, Height = (uint)height, Format = Format.B8G8R8A8_UNorm, BufferCount = 2,
            BufferUsage = Usage.RenderTargetOutput, SampleDescription = new(1, 0), SwapEffect = SwapEffect.FlipDiscard, Scaling = Scaling.None,
        });
        factory.MakeWindowAssociation(hwnd, WindowAssociationFlags.IgnoreAll);

        using (var d2dDevice = _d2d.CreateDevice(dxgi)) Pen = d2dDevice.CreateDeviceContext(DeviceContextOptions.None);
        Pen.TextAntialiasMode = Vortice.Direct2D1.TextAntialiasMode.Grayscale;
        Ink = Pen.CreateSolidColorBrush(new Color4(1, 1, 1, 1));

        using var stream = typeof(Renderer).Assembly.GetManifestResourceStream("Shaders.hlsl")!;
        string hlsl = new StreamReader(stream).ReadToEnd();
        ReadOnlySpan<byte> Code(string entry, string profile)
        {
            var code = Compiler.Compile(hlsl, entry, "Shaders.hlsl", profile, ShaderFlags.OptimizationLevel3);
            return code.Span;
        }
        ID3D11VertexShader VS(string e) => _device.CreateVertexShader(Code(e, "vs_5_0"));
        ID3D11PixelShader PS(string e) => _device.CreatePixelShader(Code(e, "ps_5_0"));
        (_roomVS, _cutVS, _boxVS, _shadowVS, _glowVS, _labelVS, _fullVS) = (VS("RoomVS"), VS("CutVS"), VS("BoxVS"), VS("ShadowVS"), VS("GlowVS"), VS("LabelVS"), VS("FullVS"));
        (_roomPS, _cutPS, _boxPS, _shadowPS, _glowPS, _dropPS, _labelPS, _behindPS, _finalPS) =
            (PS("RoomPS"), PS("CutPS"), PS("BoxPS"), PS("ShadowPS"), PS("GlowPS"), PS("DropPS"), PS("LabelPS"), PS("BehindPS"), PS("FinalPS"));

        _frame = _device.CreateBuffer((uint)Marshal.SizeOf<FrameData>(), BindFlags.ConstantBuffer, ResourceUsage.Dynamic, CpuAccessFlags.Write);
        _object = _device.CreateBuffer((uint)Marshal.SizeOf<ObjectData>(), BindFlags.ConstantBuffer, ResourceUsage.Dynamic, CpuAccessFlags.Write);

        ID3D11SamplerState Sampler(Filter filter, TextureAddressMode mode) => _device.CreateSamplerState(new SamplerDescription
        { Filter = filter, AddressU = mode, AddressV = mode, AddressW = mode, MaxAnisotropy = 8, MaxLOD = float.MaxValue, ComparisonFunc = ComparisonFunction.Never });
        _smooth = Sampler(Filter.Anisotropic, TextureAddressMode.Clamp);
        _edgeless = Sampler(Filter.MinMagMipLinear, TextureAddressMode.Border);
        _point = Sampler(Filter.MinMagMipPoint, TextureAddressMode.Clamp);

        _solid = _device.CreateRasterizerState(new RasterizerDescription(CullMode.None, FillMode.Solid) { MultisampleEnable = true, DepthClipEnable = true });
        _patch = _device.CreateRasterizerState(new RasterizerDescription(CullMode.None, FillMode.Solid) { MultisampleEnable = true, DepthClipEnable = true, ScissorEnable = true });
        _depthReset = _device.CreateDepthStencilState(new DepthStencilDescription(true, DepthWriteMask.All, ComparisonFunction.Always));
        ID3D11DepthStencilState Depth(bool on, bool write) => _device.CreateDepthStencilState(
            new DepthStencilDescription(on, write ? DepthWriteMask.All : DepthWriteMask.Zero, ComparisonFunction.LessEqual));
        (_depthOn, _depthRead, _depthOff) = (Depth(true, true), Depth(true, false), Depth(false, false));

        ID3D11BlendState Mix(bool coverage, Blend from)
        {
            var d = new BlendDescription(from, Blend.InverseSourceAlpha) { AlphaToCoverageEnable = coverage };
            if (coverage) d.RenderTarget[0].BlendEnable = false;
            return _device.CreateBlendState(d);
        }
        _coverage = Mix(true, Blend.One);
        _over = Mix(false, Blend.SourceAlpha);
        _premultiplied = Mix(false, Blend.One);

        using (var map = _device.CreateTexture2D(new Texture2DDescription(Format.R32_Typeless, ShadowSize, ShadowSize, 1, 1, BindFlags.DepthStencil | BindFlags.ShaderResource)))
        {
            _shadowDsv = _device.CreateDepthStencilView(map, new DepthStencilViewDescription(DepthStencilViewDimension.Texture2D, Format.D32_Float));
            _shadowSrv = _device.CreateShaderResourceView(map, new ShaderResourceViewDescription(ShaderResourceViewDimension.Texture2D, Format.R32_Float, 0, 1));
        }
        MakeTargets(width, height);
    }

    void MakeTargets(int width, int height)
    {
        (Width, Height) = (width, height);
        _msaa = _device.CreateTexture2D(new Texture2DDescription(Hdr, (uint)width, (uint)height, 1, 1, BindFlags.RenderTarget, sampleCount: 4));
        _msaaRtv = _device.CreateRenderTargetView(_msaa);
        _depth = _device.CreateTexture2D(new Texture2DDescription(Format.D32_Float, (uint)width, (uint)height, 1, 1, BindFlags.DepthStencil, sampleCount: 4));
        _depthDsv = _device.CreateDepthStencilView(_depth);
        _flat = _device.CreateTexture2D(new Texture2DDescription(Hdr, (uint)width, (uint)height, 1, 0, BindFlags.RenderTarget | BindFlags.ShaderResource, miscFlags: ResourceOptionFlags.GenerateMips));
        _flatSrv = _device.CreateShaderResourceView(_flat);
        _back = _chain.GetBuffer<ID3D11Texture2D>(0);
        _backRtv = _device.CreateRenderTargetView(_back);
        using var surface = _back.QueryInterface<IDXGISurface>();
        _overlay = Pen.CreateBitmapFromDxgiSurface(surface, new BitmapProperties1(new PixelFormat(Format.B8G8R8A8_UNorm, AlphaMode.Ignore), 96, 96,
                                                                                   BitmapOptions.Target | BitmapOptions.CannotDraw));
    }

    public void Resize(int width, int height)
    {
        if (width == Width && height == Height || width < 1 || height < 1) return;
        Pen.Target = null;
        _gpu.OMSetRenderTargets((ID3D11RenderTargetView?)null!, null);
        foreach (IDisposable d in new IDisposable[] { _overlay, _backRtv, _back, _flatSrv, _flat, _depthDsv, _depth, _msaaRtv, _msaa }) d.Dispose();
        _gpu.Flush();
        _chain.ResizeBuffers(0, (uint)width, (uint)height, Format.Unknown, SwapChainFlags.None).CheckError();
        MakeTargets(width, height);
    }

    // ---------- pictures ----------

    /// <summary>A picture for <see cref="Paint"/> to draw with.</summary>
    public unsafe ID2D1Bitmap1 Sheet(Pixels p)
    {
        fixed (byte* bytes = p.Bgra) return Pen.CreateBitmap(new SizeI(p.Width, p.Height), (IntPtr)bytes, (uint)p.Width * 4, new BitmapProperties1(new PixelFormat(Format.B8G8R8A8_UNorm, AlphaMode.Premultiplied), 96, 96));
    }

    public unsafe Tex Upload(Pixels p)
    {
        using var texture = _device.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm_SRgb, (uint)p.Width, (uint)p.Height, 1, 0,
            BindFlags.ShaderResource | BindFlags.RenderTarget, miscFlags: ResourceOptionFlags.GenerateMips));
        fixed (byte* bytes = p.Bgra) _gpu.UpdateSubresource(texture, 0, null, (IntPtr)bytes, (uint)p.Width * 4, 0);
        var view = _device.CreateShaderResourceView(texture);
        _gpu.GenerateMips(view);
        return new Tex(view, p.Width, p.Height);
    }

    /// <summary>
    /// A picture drawn with Direct2D; premultiplied, as Direct2D leaves it. <paramref name="mask"/>: white and black only,
    /// blended by the numbers as they are; read as colours, the letters' soft edges came out thin and dark.
    /// </summary>
    public Tex Paint(int width, int height, Action<ID2D1DeviceContext> draw, bool mask = false)
    {
        using var texture = _device.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_Typeless, (uint)width, (uint)height, 1, 0,
            BindFlags.ShaderResource | BindFlags.RenderTarget, miscFlags: ResourceOptionFlags.GenerateMips));
        // Direct2D draws only on a plain surface with one level, so the drawing goes through a second texture.
        using var canvas = _device.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)width, (uint)height, 1, 1, BindFlags.RenderTarget));
        using (var surface = canvas.QueryInterface<IDXGISurface>())
        using (var bitmap = Pen.CreateBitmapFromDxgiSurface(surface, new BitmapProperties1(new PixelFormat(Format.B8G8R8A8_UNorm, AlphaMode.Premultiplied), 96, 96,
                                                                                          BitmapOptions.Target | BitmapOptions.CannotDraw)))
        {
            Pen.Target = bitmap;
            Pen.BeginDraw();
            Pen.Clear(new Color4(0, 0, 0, 0));
            draw(Pen);
            Pen.EndDraw().CheckError();
            Pen.Target = null;
        }
        _gpu.CopySubresourceRegion(texture, 0, 0, 0, 0, canvas, 0);
        var view = _device.CreateShaderResourceView(texture, new ShaderResourceViewDescription(ShaderResourceViewDimension.Texture2D, mask ? Format.B8G8R8A8_UNorm : Format.B8G8R8A8_UNorm_SRgb));
        _gpu.GenerateMips(view);
        return new Tex(view, width, height);
    }

    readonly Dictionary<(string, float, int, Vortice.DirectWrite.TextAlignment), IDWriteTextFormat> _formats = [];

    public IDWriteTextFormat Font(float size, string family = "Segoe UI", int weight = 400, Vortice.DirectWrite.TextAlignment align = Vortice.DirectWrite.TextAlignment.Center)
    {
        if (_formats.TryGetValue((family, size, weight, align), out var known)) return known;
        var made = _write.CreateTextFormat(family, null, (FontWeight)weight, Vortice.DirectWrite.FontStyle.Normal, FontStretch.Normal, size, "");
        made.TextAlignment = align;
        return _formats[(family, size, weight, align)] = made;
    }

    /// <summary>The dots a line that is too long ends in.</summary>
    public IDWriteInlineObject Dots(IDWriteTextFormat font) => _write.CreateEllipsisTrimmingSign(font);

    public IDWriteTextLayout Layout(string text, IDWriteTextFormat font, float width, float height) => _write.CreateTextLayout(text, font, width, height);

    /// <summary>A name to put under an icon, as Windows writes them: white over a soft shadow. Cut to one line, so it covers nothing behind it, or whole.</summary>
    public Tex Label(string text, float size, float width, bool whole = false)
    {
        float most = size * (whole ? 5.5f : 1.5f);
        using var layout = Layout(text, Font(size), width, most);
        if (!whole) layout.WordWrapping = WordWrapping.NoWrap;
        using var dots = Dots(Font(size));
        layout.SetTrimming(new Trimming { Granularity = TrimmingGranularity.Character }, dots);
        var m = layout.Metrics;
        int w = (int)MathF.Ceiling(width) + 8, h = (int)MathF.Ceiling(MathF.Min(m.Height, most)) + 8;
        return Paint(w, h, pen =>
        {
            Ink.Color = new Color4(0, 0, 0, 0.17f);
            float r = MathF.Max(1, size / 13);
            for (int x = -1; x <= 1; x++)
                for (int y = -1; y <= 2; y++) pen.DrawTextLayout(new Vector2(4 + x * r, 3 + y * r), layout, Ink, DrawTextOptions.Clip);
            Ink.Color = new Color4(1, 1, 1, 1);
            pen.DrawTextLayout(new Vector2(4, 3), layout, Ink, DrawTextOptions.Clip);
        }, mask: true);
    }

    // ---------- the frame ----------

    public static readonly Vector3 Light = Vector3.Normalize(new Vector3(0.62f, -1, 0.42f));      // from the room's far left, so shadows fall towards the viewer

    unsafe void Set<T>(ID3D11Buffer buffer, in T data) where T : unmanaged
    {
        var map = _gpu.Map(buffer, D3D11Map.WriteDiscard);
        *(T*)map.DataPointer = data;
        _gpu.Unmap(buffer, 0);
    }

    /// <param name="only">The parts of the screen where something changed; the rest stays as the last frame left it. None: all of it is drawn.</param>
    public void Render(in View view, List<Drawn> things, List<Drawn> front, IReadOnlyList<Rectangle> only, Action<ID2D1DeviceContext> overlay)
    {
        float reach = view.Room.Length() * 1.12f;
        var lightView = Matrix4x4.CreateLookAt(-Light * 40, Vector3.Zero, new Vector3(0, 0, -1));
        // the walls carry the floor's sheet on (0), are dark (1) or light (2), or have a picture of their own (3), once it is there
        var walls = WallVideo?.Frame ?? Walls;
        int theme = view.WallTheme == 3 && walls is null ? 0 : view.WallTheme;
        var frame = new FrameData
        {
            VP = view.ViewProj, LVP = lightView * Matrix4x4.CreateOrthographic(reach * 2, reach * 2, 1, 80),
            Cam = view.Eye, Dim = view.Dim, Light = Light, WallTheme = theme,
            Screen = new(Width, Height), Room = view.Room, Accent = view.Accent, WallH = WallHeight, Reach = theme == 0 ? view.Reach : 0, Shade = view.Shade,
        };
        Set(_frame, frame);
        foreach (int slot in new[] { 0, 1 })
        {
            var buffer = slot == 0 ? _frame : _object;
            _gpu.VSSetConstantBuffer((uint)slot, buffer);
            _gpu.PSSetConstantBuffer((uint)slot, buffer);
        }
        _gpu.PSSetSamplers(0, [_smooth, _edgeless, _point]);
        _gpu.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        _gpu.RSSetState(_solid);

        // the shadow map
        _gpu.PSUnsetShaderResource(1);
        _gpu.OMSetRenderTargets((ID3D11RenderTargetView?)null!, _shadowDsv);
        _gpu.ClearDepthStencilView(_shadowDsv, DepthStencilClearFlags.Depth, 1, 0);
        _gpu.RSSetViewport(0, 0, ShadowSize, ShadowSize);
        _gpu.OMSetDepthStencilState(_depthOn);
        _gpu.VSSetShader(_shadowVS);
        _gpu.PSSetShader(_shadowPS);
        foreach (var t in things) { SetObject(t with { World = t.Cast * Matrix4x4.CreateTranslation(-Light * t.CastFar) }); _gpu.DrawInstanced(6, 2, 0, 0); }

        // the room and what is in it
        _gpu.OMSetRenderTargets(_msaaRtv, _depthDsv);
        _gpu.PSSetShaderResource(1, _shadowSrv);
        if (only.Count == 0)
        {
            _gpu.ClearDepthStencilView(_depthDsv, DepthStencilClearFlags.Depth, 1, 0);
            _gpu.ClearRenderTargetView(_msaaRtv, new Color4(0, 0, 0, 1));
            _gpu.RSSetViewport(0, 0, Width, Height);
            DrawRoom(things, frame, theme, walls);
        }
        foreach (var part in only)
        {
            _gpu.RSSetState(_patch);
            _gpu.RSSetScissorRect(part.X, part.Y, part.Width, part.Height);
            // clearing knows no scissors: everything there is put as far away as can be
            _gpu.RSSetViewport(0, 0, Width, Height, 1, 1);
            _gpu.OMSetDepthStencilState(_depthReset);
            _gpu.VSSetShader(_fullVS);
            _gpu.PSSetShader(null);
            _gpu.Draw(3, 0);
            _gpu.RSSetViewport(0, 0, Width, Height);
            DrawRoom(things, frame, theme, walls);
        }
        _gpu.RSSetState(_solid);
        _gpu.ResolveSubresource(_flat, 0, _msaa, 0, Hdr);

        // the things in front of a blurred room
        if (view.Dim > 0.004f)
        {
            _gpu.GenerateMips(_flatSrv);
            _gpu.ClearDepthStencilView(_depthDsv, DepthStencilClearFlags.Depth, 1, 0);
            Full(_behindPS, _flatSrv);
            frame.LVP = Matrix4x4.CreateScale(0) with { M41 = 9, M44 = 1 };     // out of the shadow map: nothing in front is shaded by the room
            Set(_frame, frame);
            DrawThings(front, frame);
            _gpu.PSUnsetShaderResource(0);
            _gpu.ResolveSubresource(_flat, 0, _msaa, 0, Hdr);
        }

        _gpu.OMSetRenderTargets(_backRtv);
        Full(_finalPS, _flatSrv);
        _gpu.PSUnsetShaderResource(0);
        _gpu.OMSetRenderTargets((ID3D11RenderTargetView?)null!, null);

        Pen.Target = _overlay;
        Pen.BeginDraw();
        overlay(Pen);
        Pen.EndDraw().CheckError();
        Pen.Target = null;
    }

    void DrawRoom(List<Drawn> things, in FrameData frame, int theme, Tex? walls)
    {
        _gpu.OMSetDepthStencilState(_depthOn);
        if (Floor is not null && FloorBlurred is not null)
        {
            _gpu.OMSetBlendState(null);
            _gpu.PSSetShaderResource(0, (FloorVideo?.Frame ?? Floor).View);
            if (theme == 3) _gpu.PSSetShaderResource(3, walls!.View);
            _gpu.PSSetShaderResource(2, FloorBlurred.View);
            _gpu.VSSetShader(_roomVS);
            _gpu.PSSetShader(_roomPS);
            _gpu.Draw(30, 0);
        }
        DrawThings(things, frame);
    }

    void Full(ID3D11PixelShader shader, ID3D11ShaderResourceView picture)
    {
        _gpu.OMSetDepthStencilState(_depthOff);
        _gpu.OMSetBlendState(null);
        _gpu.PSSetShaderResource(0, picture);
        _gpu.VSSetShader(_fullVS);
        _gpu.PSSetShader(shader);
        _gpu.Draw(3, 0);
    }

    static float Layers(in Drawn t) => t.Cut ? 14 : 1;

    void SetObject(in Drawn t)
    {
        Set(_object, new ObjectData { World = t.World, Size = new(t.Half, Layers(t)), Fx = new(t.Hover, t.Glow, t.Fade, 1), Edge = new(t.Edge, t.Lift) });
        _gpu.PSSetShaderResource(0, t.Tex.View);
    }

    void DrawThings(List<Drawn> things, in FrameData frame)
    {
        _gpu.OMSetDepthStencilState(_depthOn);
        _gpu.OMSetBlendState(_coverage);
        foreach (var t in things)
        {
            SetObject(t);
            _gpu.VSSetShader(t.Cut ? _cutVS : _boxVS);
            _gpu.PSSetShader(t.Cut ? _cutPS : _boxPS);
            if (t.Cut) _gpu.DrawInstanced(6, (uint)Layers(t), 0, 0); else _gpu.Draw(36, 0);
        }

        _gpu.OMSetDepthStencilState(_depthRead);
        _gpu.OMSetBlendState(_over);
        _gpu.VSSetShader(_glowVS);
        _gpu.PSSetShader(_dropPS);
        foreach (var t in things) if (t.Lift > 0.01f && t.Lowest) { SetObject(t with { World = t.Cast }); _gpu.Draw(6, 0); }
        _gpu.PSSetShader(_glowPS);
        foreach (var t in things) if (t.Glow > 0.01f) { SetObject(t); _gpu.Draw(6, 0); }

        _gpu.OMSetBlendState(_premultiplied);
        _gpu.VSSetShader(_labelVS);
        _gpu.PSSetShader(_labelPS);
        foreach (var t in things)
        {
            if (t.Label is null || t.LabelAlpha < 0.01f) continue;
            var (at, depth) = LabelPlace(t, frame.VP, frame.Cam);
            Set(_object, new ObjectData
            {
                Size = new(MathF.Round(at.X - t.Label.Width / 2f), MathF.Round(at.Y), t.Label.Width, t.Label.Height),
                Fx = new(0, 0, 0, t.LabelAlpha), Edge = new(depth, 0, 0, 0),
            });
            _gpu.PSSetShaderResource(0, t.Label.View);
            _gpu.Draw(6, 0);
        }
    }

    /// <summary>Where a thing's name goes: under the lowest of its corners on the screen, at the depth of the nearest.</summary>
    (Vector2 At, float Depth) LabelPlace(in Drawn t, in Matrix4x4 vp, Vector3 eye)
    {
        float left = float.MaxValue, right = float.MinValue, low = float.MinValue, near = 1;
        for (int i = 0; i < 4; i++)
        {
            var corner = Vector3.Transform(new Vector3((i & 1) == 0 ? -t.Half.X : t.Half.X, t.Half.Y, (i & 2) == 0 ? -t.Half.Z : t.Half.Z), t.World);
            var c = Vector4.Transform(new Vector4(corner, 1), vp);
            float x = (c.X / c.W * 0.5f + 0.5f) * Width, y = (0.5f - c.Y / c.W * 0.5f) * Height;
            (left, right, low, near) = (MathF.Min(left, x), MathF.Max(right, x), MathF.Max(low, y), MathF.Min(near, c.Z / c.W));
        }
        // The floor in front of an icon is nearer than the icon itself and would cover its name: the name is taken as lying
        // that much nearer too, yet still behind whatever is held above it.
        var ahead = t.World.Translation + Vector3.Normalize(eye - t.World.Translation) * (1.1f * MathF.Max(t.Half.X, t.Half.Z) + 0.6f);
        var a = Vector4.Transform(new Vector4(ahead, 1), vp);
        return (new((left + right) / 2, low + 1), MathF.Min(near, a.Z / a.W));
    }

    /// <summary>Shows the frame at the next refresh. False when the graphics card was reset or its driver updated.</summary>
    public bool Present() => _chain.Present(1, PresentFlags.None).Success;

    /// <summary>The last frame as a picture (for the test script).</summary>
    public unsafe void Save(string file)
    {
        using var copy = _device.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)Width, (uint)Height, 1, 1, BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read));
        _gpu.CopyResource(copy, _back);
        var map = _gpu.Map(copy, 0, D3D11Map.Read);
        using var bitmap = new Bitmap(Width, Height, (int)map.RowPitch, System.Drawing.Imaging.PixelFormat.Format32bppRgb, map.DataPointer);
        bitmap.Save(file);
        _gpu.Unmap(copy, 0);
    }

    public void Dispose()
    {
        Pen.Target = null;
        _chain.Dispose();
        _gpu.Dispose();
        _device.Dispose();
    }
}
