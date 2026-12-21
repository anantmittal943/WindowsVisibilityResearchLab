using System.Diagnostics;
using System.Runtime.InteropServices;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using WindowsVisibilityResearchLab.Core.Models;
using WinRT;

namespace WindowsVisibilityResearchLab.Windows.Services;

public static unsafe class Direct3DCaptureBackends
{
    private const uint D3D11_CREATE_DEVICE_BGRA_SUPPORT = 0x20;
    private const uint D3D11_SDK_VERSION = 7;
    private const int D3D_DRIVER_TYPE_HARDWARE = 1;
    private const uint D3D11_USAGE_STAGING = 3;
    private const uint D3D11_CPU_ACCESS_READ = 0x20000;
    private const uint D3D11_MAP_READ = 1;

    [DllImport("d3d11.dll")]
    private static extern int D3D11CreateDevice(
        nint pAdapter,
        int driverType,
        nint software,
        uint flags,
        nint pFeatureLevels,
        uint featureLevels,
        uint sdkVersion,
        out nint ppDevice,
        out int pFeatureLevel,
        out nint ppImmediateContext);

    [DllImport("d3d11.dll")]
    private static extern int CreateDirect3D11DeviceFromDXGIDevice(nint dxgiDevice, out nint graphicsDevice);

    [DllImport("dxgi.dll")]
    private static extern int CreateDXGIFactory1(ref Guid riid, out nint ppFactory);

    [DllImport("api-ms-win-core-winrt-string-l1-1-0.dll", CharSet = CharSet.Unicode)]
    private static extern int WindowsCreateString(string sourceString, uint length, out nint hstring);

    [DllImport("api-ms-win-core-winrt-string-l1-1-0.dll")]
    private static extern int WindowsDeleteString(nint hstring);

    [DllImport("api-ms-win-core-winrt-l1-1-0.dll")]
    private static extern int RoGetActivationFactory(nint activatableClassId, ref Guid iid, out nint factory);

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D11_TEXTURE2D_DESC
    {
        public uint Width;
        public uint Height;
        public uint MipLevels;
        public uint ArraySize;
        public uint Format;
        public uint SampleCount;
        public uint SampleQuality;
        public uint Usage;
        public uint BindFlags;
        public uint CPUAccessFlags;
        public uint MiscFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D11_MAPPED_SUBRESOURCE
    {
        public nint pData;
        public uint RowPitch;
        public uint DepthPitch;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DXGI_OUTDUPL_FRAME_INFO
    {
        public long LastPresentTime;
        public long LastMouseUpdateTime;
        public uint AccumulatedFrames;
        [MarshalAs(UnmanagedType.Bool)]
        public bool RectsCoalesced;
        [MarshalAs(UnmanagedType.Bool)]
        public bool ProtectedContentMaskedOut;
        public long PointerPositionAndShapeBufferSize;
        public uint TotalMetadataBufferSize;
        public uint PointerShapeBufferSize;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DXGI_OUTPUT_DESC
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
        public int AttachedToDesktop;
        public int Rotation;
        public nint Monitor;
    }

    [ComImport, Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IGraphicsCaptureItemInterop
    {
        [PreserveSig]
        int CreateForWindow(nint window, ref Guid iid, out nint result);

        [PreserveSig]
        int CreateForMonitor(nint monitor, ref Guid iid, out nint result);
    }

    [ComImport, Guid("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDirect3DDxgiInterfaceAccess
    {
        [PreserveSig]
        int GetInterface(ref Guid iid, out nint p);
    }

    public static ScreenshotBackendResult CaptureWithWgc(nint targetHwnd, string targetTitle)
    {
        var sw = Stopwatch.StartNew();
        nint d3dDevice = nint.Zero;
        nint d3dContext = nint.Zero;
        nint winrtDevicePtr = nint.Zero;
        nint hstring = nint.Zero;
        nint interopPtr = nint.Zero;
        nint itemPtr = nint.Zero;

        try
        {
            if (targetHwnd == nint.Zero)
            {
                return Failed(ScreenshotBackendKind.WindowsGraphicsCapture, sw, "Target HWND is zero.");
            }

            int hr = D3D11CreateDevice(nint.Zero, D3D_DRIVER_TYPE_HARDWARE, nint.Zero,
                D3D11_CREATE_DEVICE_BGRA_SUPPORT, nint.Zero, 0, D3D11_SDK_VERSION,
                out d3dDevice, out _, out d3dContext);
            if (hr < 0)
            {
                return Failed(ScreenshotBackendKind.WindowsGraphicsCapture, sw, $"D3D11CreateDevice failed (0x{hr:X8}).");
            }

            var iidDxgiDevice = new Guid("54EC77FA-1377-44E6-8C32-88FD5F44C84C");
            hr = Marshal.QueryInterface(d3dDevice, ref iidDxgiDevice, out var dxgiDevice);
            if (hr < 0)
            {
                return Failed(ScreenshotBackendKind.WindowsGraphicsCapture, sw, $"QueryInterface IDXGIDevice failed (0x{hr:X8}).");
            }

            try
            {
                hr = CreateDirect3D11DeviceFromDXGIDevice(dxgiDevice, out winrtDevicePtr);
                if (hr < 0)
                {
                    return Failed(ScreenshotBackendKind.WindowsGraphicsCapture, sw, $"CreateDirect3D11DeviceFromDXGIDevice failed (0x{hr:X8}).");
                }
            }
            finally
            {
                Marshal.Release(dxgiDevice);
            }

            var winrtDevice = MarshalInspectable<IDirect3DDevice>.FromAbi(winrtDevicePtr);

            const string className = "Windows.Graphics.Capture.GraphicsCaptureItem";
            WindowsCreateString(className, (uint)className.Length, out hstring);
            var iidInterop = typeof(IGraphicsCaptureItemInterop).GUID;
            hr = RoGetActivationFactory(hstring, ref iidInterop, out interopPtr);
            if (hr < 0)
            {
                return Failed(ScreenshotBackendKind.WindowsGraphicsCapture, sw, $"RoGetActivationFactory GraphicsCaptureItem failed (0x{hr:X8}).");
            }

            var interop = (IGraphicsCaptureItemInterop)Marshal.GetObjectForIUnknown(interopPtr);
            var iidItem = new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760");
            hr = interop.CreateForWindow(targetHwnd, ref iidItem, out itemPtr);
            if (hr < 0 || itemPtr == nint.Zero)
            {
                return Failed(ScreenshotBackendKind.WindowsGraphicsCapture, sw, $"CreateForWindow failed (0x{hr:X8}). Window may be minimized, occluded, or protected.");
            }

            var item = MarshalInspectable<GraphicsCaptureItem>.FromAbi(itemPtr);
            var size = item.Size;
            if (size.Width <= 0 || size.Height <= 0)
            {
                return Failed(ScreenshotBackendKind.WindowsGraphicsCapture, sw, "GraphicsCaptureItem reported zero dimensions.");
            }

            using var framePool = Direct3D11CaptureFramePool.CreateFreeThreaded(
                winrtDevice,
                DirectXPixelFormat.B8G8R8A8UIntNormalized,
                1,
                size);
            using var session = framePool.CreateCaptureSession(item);

            using var frameEvent = new ManualResetEventSlim(false);
            Direct3D11CaptureFrame? acquired = null;
            framePool.FrameArrived += (sender, _) =>
            {
                acquired ??= sender.TryGetNextFrame();
                if (acquired is not null)
                {
                    frameEvent.Set();
                }
            };

            session.StartCapture();
            if (!frameEvent.Wait(1500) || acquired is null)
            {
                return Failed(ScreenshotBackendKind.WindowsGraphicsCapture, sw, "Timed out waiting for first WGC frame.");
            }

            using (acquired)
            {
                var access = acquired.Surface.As<IDirect3DDxgiInterfaceAccess>();
                var iidTex2D = new Guid("6F15AAF2-D208-4E89-9AB4-489535D34F9C");
                hr = access.GetInterface(ref iidTex2D, out var texPtr);
                if (hr < 0 || texPtr == nint.Zero)
                {
                    return Failed(ScreenshotBackendKind.WindowsGraphicsCapture, sw, $"Failed to obtain ID3D11Texture2D from WGC surface (0x{hr:X8}).");
                }

                try
                {
                    return ReadTextureToResult(ScreenshotBackendKind.WindowsGraphicsCapture, d3dDevice, d3dContext, texPtr,
                        0, 0, size.Width, size.Height, targetTitle, sw);
                }
                finally
                {
                    Marshal.Release(texPtr);
                }
            }
        }
        catch (Exception ex)
        {
            return Failed(ScreenshotBackendKind.WindowsGraphicsCapture, sw, $"WGC error: {ex.Message}");
        }
        finally
        {
            if (itemPtr != nint.Zero) Marshal.Release(itemPtr);
            if (interopPtr != nint.Zero) Marshal.Release(interopPtr);
            if (hstring != nint.Zero) WindowsDeleteString(hstring);
            if (winrtDevicePtr != nint.Zero) Marshal.Release(winrtDevicePtr);
            if (d3dContext != nint.Zero) Marshal.Release(d3dContext);
            if (d3dDevice != nint.Zero) Marshal.Release(d3dDevice);
        }
    }

    public static ScreenshotBackendResult CaptureWithDxgi(int regionLeft, int regionTop, int regionWidth, int regionHeight)
    {
        var sw = Stopwatch.StartNew();
        nint factory = nint.Zero;
        nint adapter = nint.Zero;
        nint output = nint.Zero;
        nint output1 = nint.Zero;
        nint d3dDevice = nint.Zero;
        nint d3dContext = nint.Zero;
        nint dupl = nint.Zero;

        try
        {
            var iidFactory = new Guid("770AAE78-F26F-4DBA-A829-253C83D1B387");
            int hr = CreateDXGIFactory1(ref iidFactory, out factory);
            if (hr < 0)
            {
                return Failed(ScreenshotBackendKind.DxgiDesktopDuplication, sw, $"CreateDXGIFactory1 failed (0x{hr:X8}).");
            }

            // IDXGIFactory1::EnumAdapters1 is vtable slot 12
            var enumAdapters1 = (delegate* unmanaged[Stdcall]<nint, uint, out nint, int>)(*(nint**)factory)[12];
            hr = enumAdapters1(factory, 0, out adapter);
            if (hr < 0)
            {
                return Failed(ScreenshotBackendKind.DxgiDesktopDuplication, sw, $"EnumAdapters1 failed (0x{hr:X8}).");
            }

            // IDXGIAdapter::EnumOutputs is vtable slot 7
            var enumOutputs = (delegate* unmanaged[Stdcall]<nint, uint, out nint, int>)(*(nint**)adapter)[7];
            DXGI_OUTPUT_DESC matchedDesc = default;
            uint outIdx = 0;
            while (enumOutputs(adapter, outIdx++, out var candidate) >= 0)
            {
                var getDesc = (delegate* unmanaged[Stdcall]<nint, out DXGI_OUTPUT_DESC, int>)(*(nint**)candidate)[7];
                if (getDesc(candidate, out var desc) >= 0 && desc.AttachedToDesktop != 0)
                {
                    bool containsOrigin = regionLeft >= desc.Left && regionLeft < desc.Right && regionTop >= desc.Top && regionTop < desc.Bottom;
                    if (output == nint.Zero || containsOrigin)
                    {
                        if (output != nint.Zero) Marshal.Release(output);
                        output = candidate;
                        matchedDesc = desc;
                        if (containsOrigin) break;
                    }
                    else
                    {
                        Marshal.Release(candidate);
                    }
                }
                else
                {
                    Marshal.Release(candidate);
                }
            }

            if (output == nint.Zero)
            {
                return Failed(ScreenshotBackendKind.DxgiDesktopDuplication, sw, "No attached DXGI desktop output found.");
            }

            hr = D3D11CreateDevice(adapter, 0 /* UNKNOWN when adapter specified */, nint.Zero,
                D3D11_CREATE_DEVICE_BGRA_SUPPORT, nint.Zero, 0, D3D11_SDK_VERSION,
                out d3dDevice, out _, out d3dContext);
            if (hr < 0)
            {
                return Failed(ScreenshotBackendKind.DxgiDesktopDuplication, sw, $"D3D11CreateDevice failed (0x{hr:X8}).");
            }

            var iidOutput1 = new Guid("00CDDEA8-939B-4B83-A340-A685226666CC");
            hr = Marshal.QueryInterface(output, ref iidOutput1, out output1);
            if (hr < 0)
            {
                return Failed(ScreenshotBackendKind.DxgiDesktopDuplication, sw, $"QueryInterface IDXGIOutput1 failed (0x{hr:X8}).");
            }

            // IDXGIOutput1::DuplicateOutput is vtable slot 22
            var dupOutput = (delegate* unmanaged[Stdcall]<nint, nint, out nint, int>)(*(nint**)output1)[22];
            hr = dupOutput(output1, d3dDevice, out dupl);
            if (hr < 0)
            {
                return Failed(ScreenshotBackendKind.DxgiDesktopDuplication, sw, $"DuplicateOutput failed (0x{hr:X8}). Desktop Duplication may be blocked in RDP/VM or protected session.");
            }

            // IDXGIOutputDuplication::AcquireNextFrame is slot 8, ReleaseFrame is slot 14
            var acquireFrame = (delegate* unmanaged[Stdcall]<nint, uint, out DXGI_OUTDUPL_FRAME_INFO, out nint, int>)(*(nint**)dupl)[8];
            var releaseFrame = (delegate* unmanaged[Stdcall]<nint, int>)(*(nint**)dupl)[14];

            nint desktopResource = nint.Zero;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                hr = acquireFrame(dupl, 400, out _, out desktopResource);
                if (hr >= 0 && desktopResource != nint.Zero)
                {
                    break;
                }
                Thread.Sleep(50);
            }

            if (hr < 0 || desktopResource == nint.Zero)
            {
                return Failed(ScreenshotBackendKind.DxgiDesktopDuplication, sw, $"AcquireNextFrame failed (0x{hr:X8}).");
            }

            try
            {
                var iidTex2D = new Guid("6F15AAF2-D208-4E89-9AB4-489535D34F9C");
                hr = Marshal.QueryInterface(desktopResource, ref iidTex2D, out var texPtr);
                if (hr < 0)
                {
                    return Failed(ScreenshotBackendKind.DxgiDesktopDuplication, sw, $"QueryInterface ID3D11Texture2D failed (0x{hr:X8}).");
                }

                try
                {
                    int monW = matchedDesc.Right - matchedDesc.Left;
                    int monH = matchedDesc.Bottom - matchedDesc.Top;
                    int cropX = regionWidth > 0 ? Math.Clamp(regionLeft - matchedDesc.Left, 0, Math.Max(0, monW - 1)) : 0;
                    int cropY = regionHeight > 0 ? Math.Clamp(regionTop - matchedDesc.Top, 0, Math.Max(0, monH - 1)) : 0;
                    int cropW = regionWidth > 0 ? Math.Min(regionWidth, monW - cropX) : monW;
                    int cropH = regionHeight > 0 ? Math.Min(regionHeight, monH - cropY) : monH;

                    return ReadTextureToResult(ScreenshotBackendKind.DxgiDesktopDuplication, d3dDevice, d3dContext, texPtr,
                        cropX, cropY, Math.Max(1, cropW), Math.Max(1, cropH), $"Display {matchedDesc.DeviceName}", sw);
                }
                finally
                {
                    Marshal.Release(texPtr);
                }
            }
            finally
            {
                Marshal.Release(desktopResource);
                _ = releaseFrame(dupl);
            }
        }
        catch (Exception ex)
        {
            return Failed(ScreenshotBackendKind.DxgiDesktopDuplication, sw, $"DXGI Desktop Duplication error: {ex.Message}");
        }
        finally
        {
            if (dupl != nint.Zero) Marshal.Release(dupl);
            if (output1 != nint.Zero) Marshal.Release(output1);
            if (output != nint.Zero) Marshal.Release(output);
            if (d3dContext != nint.Zero) Marshal.Release(d3dContext);
            if (d3dDevice != nint.Zero) Marshal.Release(d3dDevice);
            if (adapter != nint.Zero) Marshal.Release(adapter);
            if (factory != nint.Zero) Marshal.Release(factory);
        }
    }

    private static ScreenshotBackendResult ReadTextureToResult(
        ScreenshotBackendKind kind,
        nint d3dDevice,
        nint d3dContext,
        nint srcTexture,
        int cropX,
        int cropY,
        int cropW,
        int cropH,
        string targetTitle,
        Stopwatch sw)
    {
        // ID3D11Texture2D::GetDesc is slot 10
        var getDesc = (delegate* unmanaged[Stdcall]<nint, out D3D11_TEXTURE2D_DESC, void>)(*(nint**)srcTexture)[10];
        getDesc(srcTexture, out var srcDesc);

        var stagingDesc = new D3D11_TEXTURE2D_DESC
        {
            Width = srcDesc.Width,
            Height = srcDesc.Height,
            MipLevels = 1,
            ArraySize = 1,
            Format = srcDesc.Format,
            SampleCount = 1,
            SampleQuality = 0,
            Usage = D3D11_USAGE_STAGING,
            BindFlags = 0,
            CPUAccessFlags = D3D11_CPU_ACCESS_READ,
            MiscFlags = 0
        };

        // ID3D11Device::CreateTexture2D is slot 5
        var createTex = (delegate* unmanaged[Stdcall]<nint, in D3D11_TEXTURE2D_DESC, nint, out nint, int>)(*(nint**)d3dDevice)[5];
        int hr = createTex(d3dDevice, in stagingDesc, nint.Zero, out var stagingTex);
        if (hr < 0 || stagingTex == nint.Zero)
        {
            return Failed(kind, sw, $"CreateTexture2D staging failed (0x{hr:X8}).");
        }

        try
        {
            // ID3D11DeviceContext::CopyResource is slot 47, Map is slot 14, Unmap is slot 15
            var copyResource = (delegate* unmanaged[Stdcall]<nint, nint, nint, void>)(*(nint**)d3dContext)[47];
            var map = (delegate* unmanaged[Stdcall]<nint, nint, uint, uint, uint, out D3D11_MAPPED_SUBRESOURCE, int>)(*(nint**)d3dContext)[14];
            var unmap = (delegate* unmanaged[Stdcall]<nint, nint, uint, void>)(*(nint**)d3dContext)[15];

            copyResource(d3dContext, stagingTex, srcTexture);
            hr = map(d3dContext, stagingTex, 0, D3D11_MAP_READ, 0, out var mapped);
            if (hr < 0 || mapped.pData == nint.Zero)
            {
                return Failed(kind, sw, $"ID3D11DeviceContext::Map failed (0x{hr:X8}).");
            }

            try
            {
                int safeW = Math.Min(cropW, (int)srcDesc.Width - cropX);
                int safeH = Math.Min(cropH, (int)srcDesc.Height - cropY);
                var pixels = new byte[safeW * safeH * 4];
                int rowBytes = safeW * 4;

                for (int y = 0; y < safeH; y++)
                {
                    nint srcRow = mapped.pData + (nint)((cropY + y) * mapped.RowPitch + (cropX * 4));
                    Marshal.Copy(srcRow, pixels, y * rowBytes, rowBytes);
                }

                var png = ImageContentValidator.EncodeBgraToPng(pixels, safeW, safeH);
                var analysis = ImageContentValidator.AnalyzeBgraPixels(pixels, safeW, safeH);

                return new ScreenshotBackendResult
                {
                    Backend = kind,
                    Success = !analysis.IsLikelyBlackOrBlank,
                    TargetTitle = targetTitle,
                    Width = safeW,
                    Height = safeH,
                    DurationMs = sw.ElapsedMilliseconds,
                    ImagePng = png,
                    ImageAnalysis = analysis,
                    ErrorMessage = analysis.IsLikelyBlackOrBlank ? analysis.Summary : null,
                    Notes = analysis.Summary
                };
            }
            finally
            {
                unmap(d3dContext, stagingTex, 0);
            }
        }
        finally
        {
            Marshal.Release(stagingTex);
        }
    }

    private static ScreenshotBackendResult Failed(ScreenshotBackendKind kind, Stopwatch sw, string error) => new()
    {
        Backend = kind,
        Success = false,
        DurationMs = sw.ElapsedMilliseconds,
        ErrorMessage = error,
        Notes = error
    };
}
