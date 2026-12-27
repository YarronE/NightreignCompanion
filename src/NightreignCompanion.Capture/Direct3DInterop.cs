using System.Runtime.InteropServices;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX.Direct3D11;
using WinRT;

namespace NightreignCompanion.Capture;

/// <summary>Small native ABI boundary for documented Windows capture and D3D11 APIs.</summary>
internal sealed unsafe class Direct3DInterop : IDisposable
{
    private nint _device;
    private nint _context;
    private nint _staging;
    private uint _stagingWidth;
    private uint _stagingHeight;
    internal IDirect3DDevice Device { get; }
    private static readonly Guid DxgiDeviceId = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
    private static readonly Guid Texture2DId = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
    private static readonly Guid DxgiAccessId = new("a9b3d012-3df2-4ee3-b8d1-8695f457d3c1");

    internal Direct3DInterop()
    {
        var result = D3D11CreateDevice(0, 1, 0, 0x20, 0, 0, 7, out _device, out _, out _context);
        if (result < 0)
        {
            Release(ref _context); Release(ref _device);
            result = D3D11CreateDevice(0, 5, 0, 0x20, 0, 0, 7, out _device, out _, out _context);
        }
        Marshal.ThrowExceptionForHR(result);
        nint dxgi = 0;
        nint inspectable = 0;
        try
        {
            var id = DxgiDeviceId;
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(_device, in id, out dxgi));
            Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out inspectable));
            Device = MarshalInterface<IDirect3DDevice>.FromAbi(inspectable);
        }
        catch
        {
            Release(ref _context); Release(ref _device);
            throw;
        }
        finally { Release(ref inspectable); Release(ref dxgi); }
    }

    internal static GraphicsCaptureItem CreateForWindow(nint hwnd)
    {
        var className = "Windows.Graphics.Capture.GraphicsCaptureItem";
        var interopId = new Guid("3628e81b-3cac-4c60-b7f4-23ce0e0c3356");
        var itemId = new Guid("79c3f95b-31f7-4ec2-a464-632ef5d30760");
        nint name = 0, factory = 0, item = 0;
        try
        {
            Marshal.ThrowExceptionForHR(WindowsCreateString(className, className.Length, out name));
            Marshal.ThrowExceptionForHR(RoGetActivationFactory(name, ref interopId, out factory));
            var method = (delegate* unmanaged[Stdcall]<nint, nint, Guid*, nint*, int>)(*(nint**)factory)[3];
            Marshal.ThrowExceptionForHR(method(factory, hwnd, &itemId, &item));
            return MarshalInterface<GraphicsCaptureItem>.FromAbi(item);
        }
        finally
        {
            Release(ref item); Release(ref factory);
            if (name != 0) _ = WindowsDeleteString(name);
        }
    }

    internal byte[] CopyClient(IDirect3DSurface surface, int contentWidth, int contentHeight, PhysicalRect crop)
    {
        nint texture = 0;
        nint access = 0;
        var surfaceAbi = MarshalInterface<IDirect3DSurface>.FromManaged(surface);
        try
        {
            var accessId = DxgiAccessId;
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(surfaceAbi, in accessId, out access));
            var textureId = Texture2DId;
            var getInterface = (delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)(*(nint**)access)[3];
            Marshal.ThrowExceptionForHR(getInterface(access, &textureId, &texture));
            var desc = new TextureDescription();
            var getDesc = (delegate* unmanaged[Stdcall]<nint, TextureDescription*, void>)(*(nint**)texture)[10];
            getDesc(texture, &desc);
            if (desc.Format != 87 || contentWidth > desc.Width || contentHeight > desc.Height || crop.X < 0 || crop.Y < 0 || crop.Right > contentWidth || crop.Bottom > contentHeight)
                throw new InvalidOperationException("捕获像素格式或客户端裁剪范围不匹配，已暂缓图像。");
            if (crop.Width <= 0 || crop.Height <= 0 || (long)crop.Width * crop.Height > 33_554_432)
                throw new InvalidOperationException("捕获尺寸无效或超过本次试用的内存上限。");
            EnsureStaging(desc.Width, desc.Height);
            var copy = (delegate* unmanaged[Stdcall]<nint, nint, nint, void>)(*(nint**)_context)[47];
            copy(_context, _staging, texture);
            var mapped = new MappedResource();
            var map = (delegate* unmanaged[Stdcall]<nint, nint, uint, uint, uint, MappedResource*, int>)(*(nint**)_context)[14];
            Marshal.ThrowExceptionForHR(map(_context, _staging, 0, 1, 0, &mapped));
            try
            {
                var stride = checked(crop.Width * 4);
                var bytes = new byte[checked(stride * crop.Height)];
                if (mapped.Data == 0 || mapped.RowPitch < desc.Width * 4) throw new InvalidOperationException("捕获纹理不可读。");
                for (var row = 0; row < crop.Height; row++)
                    Marshal.Copy(mapped.Data + checked((int)((row + crop.Y) * mapped.RowPitch + crop.X * 4)), bytes, row * stride, stride);
                return bytes;
            }
            finally
            {
                var unmap = (delegate* unmanaged[Stdcall]<nint, nint, uint, void>)(*(nint**)_context)[15];
                unmap(_context, _staging, 0);
            }
        }
        finally
        {
            Release(ref texture); Release(ref access);
            if (surfaceAbi != 0) MarshalInterface<IDirect3DSurface>.DisposeAbi(surfaceAbi);
        }
    }

    private void EnsureStaging(uint width, uint height)
    {
        if (_staging != 0 && width == _stagingWidth && height == _stagingHeight) return;
        Release(ref _staging);
        var desc = new TextureDescription { Width = width, Height = height, MipLevels = 1, ArraySize = 1, Format = 87, SampleCount = 1, Usage = 3, CpuAccessFlags = 0x20000 };
        nint staging = 0;
        var create = (delegate* unmanaged[Stdcall]<nint, TextureDescription*, nint, nint*, int>)(*(nint**)_device)[5];
        Marshal.ThrowExceptionForHR(create(_device, &desc, 0, &staging));
        _staging = staging; _stagingWidth = width; _stagingHeight = height;
    }

    public void Dispose()
    {
        try { Device.Dispose(); }
        finally { Release(ref _staging); Release(ref _context); Release(ref _device); }
    }

    private static void Release(ref nint pointer)
    {
        if (pointer == 0) return;
        _ = Marshal.Release(pointer);
        pointer = 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TextureDescription
    {
        internal uint Width, Height, MipLevels, ArraySize, Format, SampleCount, SampleQuality, Usage, BindFlags, CpuAccessFlags, MiscFlags;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct MappedResource { internal nint Data; internal uint RowPitch, DepthPitch; }
    [DllImport("d3d11.dll")] private static extern int D3D11CreateDevice(nint adapter, uint driverType, nint software, uint flags, nint featureLevels, uint featureLevelCount, uint sdkVersion, out nint device, out uint featureLevel, out nint immediateContext);
    [DllImport("d3d11.dll")] private static extern int CreateDirect3D11DeviceFromDXGIDevice(nint dxgiDevice, out nint graphicsDevice);
    [DllImport("combase.dll", CharSet = CharSet.Unicode)] private static extern int WindowsCreateString(string value, int length, out nint text);
    [DllImport("combase.dll")] private static extern int WindowsDeleteString(nint text);
    [DllImport("combase.dll")] private static extern int RoGetActivationFactory(nint classId, ref Guid interfaceId, out nint factory);
}
