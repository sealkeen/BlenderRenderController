using System.Runtime.InteropServices;

namespace BlenderRenderController.Services;

// Invoked only in a short-lived child process: --gpu-probe.
// A blocked vendor driver call can therefore be terminated by the parent.
public static class GpuProbe
{
    private const uint D3DDriverTypeHardware = 1;
    private const uint D3DSdkVersion = 7;

    [DllImport("d3d11.dll", CallingConvention = CallingConvention.StdCall)]
    private static extern int D3D11CreateDevice(
        IntPtr pAdapter, uint driverType, IntPtr software, uint flags,
        IntPtr featureLevels, uint featureLevelsCount, uint sdkVersion,
        out IntPtr device, out uint featureLevel, out IntPtr immediateContext);

    public static int Run()
    {
        if (!OperatingSystem.IsWindows()) return 2;

        IntPtr device = IntPtr.Zero, context = IntPtr.Zero;
        try
        {
            int hr = D3D11CreateDevice(IntPtr.Zero, D3DDriverTypeHardware,
                IntPtr.Zero, 0, IntPtr.Zero, 0, D3DSdkVersion,
                out device, out _, out context);
            if (hr < 0) return 10;
            return 0;
        }
        catch { return 11; }
        finally
        {
            if (context != IntPtr.Zero) Marshal.Release(context);
            if (device != IntPtr.Zero) Marshal.Release(device);
        }
    }
}
