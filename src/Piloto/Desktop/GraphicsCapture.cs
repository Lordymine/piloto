// GPU screen capture: Windows Graphics Capture into a Bitmap (one capture per monitor, stitched into the
// virtual desktop), with the CPU capture as the fallback.
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;
namespace Piloto.Desktop;

/// <summary>
/// Windows Graphics Capture (the shared-texture path the ChatGPT app uses): a D3D11 device, a capture item per
/// monitor, a free-threaded frame pool and the frame copied to a <see cref="Bitmap"/>. The system cursor is not
/// captured (the caller draws it); nothing here throws to the caller: a failure returns null and
/// <see cref="Capture.Screen"/> keeps its CPU path.
/// </summary>
internal static class GraphicsCapture
{
    // How long a failed capture keeps the GPU path off (a broken session must not cost a timeout on every step).
    const int RetryAfterMs = 60000;
    static long unavailableUntil;
    /// <summary>Why the last capture failed (for the diagnostic mode); null after a success.</summary>
    internal static string? LastError { get; private set; }

    /// <summary>The whole virtual desktop (every monitor), or null when the GPU path is unavailable.</summary>
    internal static Bitmap? Screen()
    {
        if (Environment.TickCount64 < Volatile.Read(ref unavailableUntil)) return null;
        try
        {
            var all = Monitors.All;
            var bitmap = new Bitmap(all.Width, all.Height);
            try
            {
                using var graphics = Graphics.FromImage(bitmap);
                foreach (var screen in System.Windows.Forms.Screen.AllScreens)
                {
                    using var shot = Monitor(screen);
                    graphics.DrawImageUnscaled(shot, screen.Bounds.X - all.X, screen.Bounds.Y - all.Y);
                }
                LastError = null;
                return bitmap;
            }
            catch { bitmap.Dispose(); throw; }
        }
        catch (Exception e)
        {
            LastError = e.GetType().Name + ": " + e.Message;
            Volatile.Write(ref unavailableUntil, Environment.TickCount64 + RetryAfterMs);
            return null;
        }
    }

    // One monitor: its capture item, one frame of a fresh session and the pixels as a bitmap.
    static Bitmap Monitor(System.Windows.Forms.Screen screen)
    {
        var device = SharedDevice.Value ?? throw new InvalidOperationException("No D3D device for the screen capture.");
        var center = new NativePoint { X = screen.Bounds.Left + screen.Bounds.Width / 2, Y = screen.Bounds.Top + screen.Bounds.Height / 2 };
        var item = Item(MonitorFromPoint(center, 2));
        var size = item.Size;
        using var pool = Direct3D11CaptureFramePool.CreateFreeThreaded(device,
            DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, size);
        using var session = pool.CreateCaptureSession(item);
        session.IsCursorCaptureEnabled = false;
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Arrived(Direct3D11CaptureFramePool sender, object args) => ready.TrySetResult();
        pool.FrameArrived += Arrived;
        try
        {
            session.StartCapture();
            if (!ready.Task.Wait(TimeSpan.FromSeconds(2))) throw new TimeoutException("Screen capture timed out.");
            using var frame = pool.TryGetNextFrame() ?? throw new InvalidOperationException("No screen frame.");
            using var software = SoftwareBitmap.CreateCopyFromSurfaceAsync(frame.Surface, BitmapAlphaMode.Ignore)
                .AsTask().GetAwaiter().GetResult();
            return Bitmap(software);
        }
        finally { pool.FrameArrived -= Arrived; }
    }

    // The software bitmap's pixels (BGRA) into a 32-bit bitmap.
    static Bitmap Bitmap(SoftwareBitmap software)
    {
        int width = software.PixelWidth, height = software.PixelHeight;
        var bytes = new byte[width * height * 4];
        var buffer = new Windows.Storage.Streams.Buffer((uint)bytes.Length);
        software.CopyToBuffer(buffer);
        using var reader = Windows.Storage.Streams.DataReader.FromBuffer(buffer);
        reader.ReadBytes(bytes);
        var bitmap = new Bitmap(width, height, PixelFormat.Format32bppRgb);
        var data = bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
        try { Marshal.Copy(bytes, 0, data.Scan0, bytes.Length); } finally { bitmap.UnlockBits(data); }
        return bitmap;
    }

    // The capture item of a monitor (the interop interface of the GraphicsCaptureItem factory).
    static GraphicsCaptureItem Item(IntPtr monitor)
    {
        var reference = WinRT.ActivationFactory.Get("Windows.Graphics.Capture.GraphicsCaptureItem");
        var interop = (IGraphicsCaptureItemInterop)Marshal.GetObjectForIUnknown(reference.ThisPtr);
        var iid = ItemIid;
        if (interop.CreateForMonitor(monitor, in iid, out var pointer) < 0) throw new InvalidOperationException("No capture item.");
        try { return WinRT.MarshalInspectable<GraphicsCaptureItem>.FromAbi(pointer); }
        catch { Marshal.Release(pointer); throw; }
    }

    // The ABI IID of Windows.Graphics.Capture.IGraphicsCaptureItem (the projected type's GUID is a managed id).
    static readonly Guid ItemIid = new("79c3f95b-31f7-4ec2-a464-632ef5d30760");

    // The WinRT Direct3D device every capture uses, made once from a D3D11 device.
    static readonly Lazy<IDirect3DDevice?> SharedDevice = new(CreateDevice);
    static IDirect3DDevice? CreateDevice()
    {
        IntPtr device = 0, context = 0, dxgi = 0, inspectable = 0;
        try
        {
            // D3D11_CREATE_DEVICE_BGRA_SUPPORT: the capture surfaces are BGRA.
            if (D3D11CreateDevice(0, 1, 0, 0x20, 0, 0, 7, out device, out _, out context) < 0 || device == 0) return null;
            var iid = new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
            if (Marshal.QueryInterface(device, in iid, out dxgi) != 0 || dxgi == 0) return null;
            if (CreateDirect3D11DeviceFromDXGIDevice(dxgi, out inspectable) < 0 || inspectable == 0) return null;
            // FromAbi takes ownership of the inspectable reference.
            return WinRT.MarshalInspectable<IDirect3DDevice>.FromAbi(inspectable);
        }
        finally
        {
            if (dxgi != 0) Marshal.Release(dxgi);
            if (context != 0) Marshal.Release(context);
            if (device != 0) Marshal.Release(device);
        }
    }

    [StructLayout(LayoutKind.Sequential)] struct NativePoint { public int X, Y; }
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(NativePoint point, uint flags);
    [DllImport("d3d11.dll")] static extern int D3D11CreateDevice(IntPtr adapter, int driverType, IntPtr software, uint flags,
        IntPtr featureLevels, uint featureLevelsCount, uint sdkVersion, out IntPtr device, out int featureLevel, out IntPtr context);
    [DllImport("d3d11.dll")] static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice, out IntPtr graphicsDevice);

}

/// <summary>The COM interop interface of the GraphicsCaptureItem factory (creates an item for a window or monitor).</summary>
[ComImport, Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IGraphicsCaptureItemInterop
{
    /// <summary>Creates the capture item of a window.</summary>
    [PreserveSig] int CreateForWindow(IntPtr window, in Guid iid, out IntPtr item);
    /// <summary>Creates the capture item of a monitor.</summary>
    [PreserveSig] int CreateForMonitor(IntPtr monitor, in Guid iid, out IntPtr item);
}