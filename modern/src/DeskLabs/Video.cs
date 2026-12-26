using System.Runtime.InteropServices;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace DeskLabs;

/// <summary>A live wallpaper: a video played round and round, without sound, by Windows' own player (Media Foundation),
/// decoded by the graphics card straight into a texture.</summary>
sealed class Video : IDisposable
{
    static readonly string[] Kinds = [".mp4", ".m4v", ".mov", ".wmv", ".avi", ".mkv", ".webm"];
    public static bool Is(string? file) => file is not null && Kinds.Contains(Path.GetExtension(file).ToLowerInvariant());

    public readonly string File;
    /// <summary>What is on now; null until the first frame is there.</summary>
    public Tex? Frame { get; private set; }
    public bool Failed => _heard.Failed;

    readonly ID3D11Device _device;
    readonly ID3D11DeviceContext _gpu;
    readonly IMFMediaEngine _player;
    readonly Heard _heard = new();
    ID3D11Texture2D? _plain, _seen;
    bool _paused;

    public Video(ID3D11Device device, ID3D11DeviceContext gpu, string file)
    {
        (_device, _gpu, File) = (device, gpu, file);
        Marshal.ThrowExceptionForHR(MFStartup(0x20070, 0));
        Marshal.ThrowExceptionForHR(MFCreateDXGIDeviceManager(out uint token, out var manager));
        Marshal.ThrowExceptionForHR(manager.ResetDevice(device.NativePointer, token));
        Marshal.ThrowExceptionForHR(MFCreateAttributes(out var how, 3));
        how.SetUnknown(new("c60381b8-83a4-41f8-a3d0-de05076849a9") /* CALLBACK */, _heard);
        how.SetUnknown(new("065702da-1094-486d-8617-ee7cc4ee4648") /* DXGI_MANAGER */, manager);
        how.SetUINT32(new("5066893c-8cf9-42bc-8b8a-472212e52726") /* VIDEO_OUTPUT_FORMAT */, (int)Format.B8G8R8A8_UNorm);
        var maker = (IMFMediaEngineClassFactory)Activator.CreateInstance(Type.GetTypeFromCLSID(new("b44392da-499b-446b-a4cb-005fead0e6d5"))!)!;
        Marshal.ThrowExceptionForHR(maker.CreateInstance(4 /* FORCEMUTE */, how, out _player));
        _player.SetLoop(1);
        _player.SetAutoPlay(1);
        _player.SetSource(new Uri(file).AbsoluteUri);
    }

    public void Pause(bool paused)
    {
        if (paused == _paused) return;
        _paused = paused;
        if (paused) _player.Pause(); else _player.Play();
    }

    /// <summary>Takes the next frame, if there is one.</summary>
    public bool Next()
    {
        if (_paused || Failed || _player.OnVideoStreamTick(out _) != 0) return false;
        if (_plain is null)
        {
            if (_player.GetNativeVideoSize(out uint w, out uint h) != 0 || w == 0 || h == 0) return false;
            _plain = _device.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, w, h, 1, 1, BindFlags.RenderTarget | BindFlags.ShaderResource));
            _seen = _device.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm_SRgb, w, h, 1, 0, BindFlags.RenderTarget | BindFlags.ShaderResource, miscFlags: ResourceOptionFlags.GenerateMips));
            _whole = new() { Right = (int)w, Bottom = (int)h };
        }
        if (_player.TransferVideoFrame(_plain.NativePointer, IntPtr.Zero, ref _whole, IntPtr.Zero) != 0) return false;
        _gpu.CopySubresourceRegion(_seen!, 0, 0, 0, 0, _plain, 0);      // the player writes plain numbers, the room reads them as colours
        Frame ??= new Tex(_device.CreateShaderResourceView(_seen!), _whole.Right, _whole.Bottom);
        _gpu.GenerateMips(Frame.View);
        return true;
    }

    RECT _whole;

    public void Dispose()
    {
        _player.Shutdown();
        Frame?.Dispose(); _seen?.Dispose(); _plain?.Dispose();
    }

    sealed class Heard : IMFMediaEngineNotify
    {
        public volatile bool Failed;
        public int EventNotify(uint what, IntPtr one, uint two) { if (what == 5 /* ERROR */) Failed = true; return 0; }
    }

    [DllImport("mfplat.dll")] static extern int MFStartup(int version, int flags);
    [DllImport("mfplat.dll")] static extern int MFCreateAttributes(out IMFAttributes made, int room);
    [DllImport("mfplat.dll")] static extern int MFCreateDXGIDeviceManager(out uint token, out IMFDXGIDeviceManager made);

    // Of each interface only what is used is spelled out; the rest keeps its place in the table.
    [ComImport, Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFAttributes
    {
        void GetItem(); void GetItemType(); void CompareItem(); void Compare(); void GetUINT32(); void GetUINT64(); void GetDouble(); void GetGUID(); void GetStringLength();
        void GetString(); void GetAllocatedString(); void GetBlobSize(); void GetBlob(); void GetAllocatedBlob(); void GetUnknown(); void SetItem(); void DeleteItem(); void DeleteAllItems();
        void SetUINT32([MarshalAs(UnmanagedType.LPStruct)] Guid key, int value);
        void SetUINT64(); void SetDouble(); void SetGUID(); void SetString(); void SetBlob();
        void SetUnknown([MarshalAs(UnmanagedType.LPStruct)] Guid key, [MarshalAs(UnmanagedType.IUnknown)] object value);
    }

    [ComImport, Guid("eb533d5d-2db6-40f8-97a9-494692014f07"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFDXGIDeviceManager
    {
        void CloseDeviceHandle(); void GetVideoService(); void LockDevice(); void OpenDeviceHandle();
        [PreserveSig] int ResetDevice(IntPtr device, uint token);
    }

    [ComImport, Guid("4D645ACE-26AA-4688-9BE1-DF3516990B93"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFMediaEngineClassFactory { [PreserveSig] int CreateInstance(int flags, IMFAttributes how, out IMFMediaEngine player); }

    [ComImport, Guid("fee7c112-e776-42b5-9bbf-0048524e2bd5"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFMediaEngineNotify { [PreserveSig] int EventNotify(uint what, IntPtr one, uint two); }

    [ComImport, Guid("98a1b0bb-03eb-4935-ae7c-93c1fa0e1c93"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFMediaEngine
    {
        void GetError(); void SetErrorCode(); void SetSourceElements();
        [PreserveSig] int SetSource([MarshalAs(UnmanagedType.BStr)] string url);
        void GetCurrentSource(); void GetNetworkState(); void GetPreload(); void SetPreload(); void GetBuffered(); void Load(); void CanPlayType(); void GetReadyState(); void IsSeeking();
        void GetCurrentTime(); void SetCurrentTime(); void GetStartTime(); void GetDuration(); void IsPaused(); void GetDefaultPlaybackRate(); void SetDefaultPlaybackRate();
        void GetPlaybackRate(); void SetPlaybackRate(); void GetPlayed(); void GetSeekable(); void IsEnded(); void GetAutoPlay();
        [PreserveSig] int SetAutoPlay(int on);
        void GetLoop();
        [PreserveSig] int SetLoop(int on);
        [PreserveSig] int Play();
        [PreserveSig] int Pause();
        void GetMuted(); void SetMuted(); void GetVolume(); void SetVolume(); void HasVideo(); void HasAudio();
        [PreserveSig] int GetNativeVideoSize(out uint width, out uint height);
        void GetVideoAspectRatio();
        [PreserveSig] int Shutdown();
        [PreserveSig] int TransferVideoFrame(IntPtr texture, IntPtr from, ref RECT to, IntPtr border);
        [PreserveSig] int OnVideoStreamTick(out long at);
    }
}
