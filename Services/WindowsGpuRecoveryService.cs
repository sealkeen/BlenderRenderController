using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using BlenderRenderController.Abstractions;
using BlenderRenderController.Models;
using Microsoft.Extensions.Options;

namespace BlenderRenderController.Services;

public sealed class WindowsGpuRecoveryService : IGpuRecoveryService
{
    private readonly RenderOptions _options;
    private readonly IRenderLogStore _logs;

    public WindowsGpuRecoveryService(IOptions<RenderOptions> options, IRenderLogStore logs)
    {
        _options = options.Value;
        _logs = logs;
    }

    public async Task<bool> IsDriverResponsiveAsync(Guid jobId, CancellationToken ct)
    {
        var result = await RunProbeAsync(ct);
        _logs.Add(jobId, RenderLogKind.Gpu, result.Message);
        return result.Success;
    }

    public async Task<GpuRecoveryResult> TryRecoverAsync(Guid jobId, CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows())
            return new(false, false, false, false, "GPU PnP recovery is Windows-only.");

        var probe = await RunProbeAsync(ct);
        _logs.Add(jobId, RenderLogKind.Gpu, probe.Message);
        if (probe.Success)
            return new(probe.TimedOut, true, false, false,
                "GPU probe succeeded; no driver restart was necessary.");

        _logs.Add(jobId, RenderLogKind.Gpu,
            "GPU probe failed or timed out. Checking the single display adapter before recovery.");

        try
        {
            var adapter = NativeDisplayDevice.FindExactlyOnePresentDisplayAdapter();
            _logs.Add(jobId, RenderLogKind.Gpu, $"Target display adapter: {adapter.Name}");

            NativeDisplayDevice.Disable(adapter.DevInst);
            await Task.Delay(TimeSpan.FromSeconds(_options.GpuRestartWaitSeconds), ct);
            NativeDisplayDevice.Enable(adapter.DevInst);

            var deadline = DateTimeOffset.UtcNow.AddSeconds(_options.GpuRecoveryVerifySeconds);
            while (DateTimeOffset.UtcNow < deadline)
            {
                ct.ThrowIfCancellationRequested();
                await Task.Delay(1000, ct);
                var verify = await RunProbeAsync(ct);
                if (verify.Success)
                {
                    _logs.Add(jobId, RenderLogKind.Gpu,
                        "GPU driver restarted and D3D11 probe recovered successfully.");
                    return new(probe.TimedOut, false, true, true,
                        "GPU driver restarted; responsiveness verified.");
                }
            }

            _logs.Add(jobId, RenderLogKind.Gpu,
                "GPU restart was issued, but the D3D11 probe did not recover before timeout.");
            return new(probe.TimedOut, false, true, false,
                "Restart issued, but GPU responsiveness could not be verified.");
        }
        catch (Exception ex)
        {
            _logs.Add(jobId, RenderLogKind.Gpu, $"GPU recovery failed: {ex}");
            return new(probe.TimedOut, false, false, false, ex.Message);
        }
    }

    private async Task<(bool Success, bool TimedOut, string Message)> RunProbeAsync(CancellationToken ct)
    {
        var processPath = Environment.ProcessPath
            ?? throw new InvalidOperationException("Cannot determine current executable path.");

        var psi = new ProcessStartInfo
        {
            FileName = processPath,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        // When hosted as `dotnet MyApp.dll`, re-launch dotnet with this assembly.
        if (Path.GetFileNameWithoutExtension(processPath)
            .Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            psi.ArgumentList.Add(Assembly.GetEntryAssembly()!.Location);
        }
        psi.ArgumentList.Add("--gpu-probe");

        using var p = new Process { StartInfo = psi };
        p.Start();

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(_options.GpuProbeTimeoutSeconds));
        try
        {
            await p.WaitForExitAsync(timeout.Token);
            return p.ExitCode == 0
                ? (true, false, "D3D11 hardware-device probe succeeded.")
                : (false, false, $"D3D11 hardware-device probe failed (exit {p.ExitCode}).");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            try { p.Kill(entireProcessTree: true); } catch { }
            return (false, true, "D3D11 hardware-device probe timed out; probe process terminated.");
        }
    }
}

internal static class NativeDisplayDevice
{
    private static readonly Guid DisplayClassGuid =
        new("4d36e968-e325-11ce-bfc1-08002be10318");

    private const uint DigcfPresent = 0x00000002;
    private const uint SpdrpFriendlyName = 0x0000000C;
    private const int ErrorNoMoreItems = 259;

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVINFO_DATA
    {
        public int cbSize;
        public Guid ClassGuid;
        public uint DevInst;
        public IntPtr Reserved;
    }

    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr SetupDiGetClassDevs(
        ref Guid classGuid, string? enumerator, IntPtr hwndParent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInfo(
        IntPtr deviceInfoSet, uint memberIndex, ref SP_DEVINFO_DATA deviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool SetupDiGetDeviceRegistryProperty(
        IntPtr deviceInfoSet, ref SP_DEVINFO_DATA deviceInfoData,
        uint property, out uint propertyRegDataType,
        StringBuilder propertyBuffer, uint propertyBufferSize, out uint requiredSize);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [DllImport("cfgmgr32.dll")]
    private static extern int CM_Disable_DevNode(uint devInst, uint flags);

    [DllImport("cfgmgr32.dll")]
    private static extern int CM_Enable_DevNode(uint devInst, uint flags);

    public sealed record DisplayAdapter(uint DevInst, string Name);

    public static DisplayAdapter FindExactlyOnePresentDisplayAdapter()
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException();

        var guid = DisplayClassGuid;
        IntPtr set = SetupDiGetClassDevs(ref guid, null, IntPtr.Zero, DigcfPresent);
        if (set == new IntPtr(-1))
            throw new InvalidOperationException($"SetupDiGetClassDevs failed: {Marshal.GetLastWin32Error()}");

        try
        {
            var found = new List<DisplayAdapter>();
            for (uint i = 0; ; i++)
            {
                var data = new SP_DEVINFO_DATA { cbSize = Marshal.SizeOf<SP_DEVINFO_DATA>() };
                if (!SetupDiEnumDeviceInfo(set, i, ref data))
                {
                    int error = Marshal.GetLastWin32Error();
                    if (error == ErrorNoMoreItems) break;
                    throw new InvalidOperationException($"SetupDiEnumDeviceInfo failed: {error}");
                }

                var name = new StringBuilder(512);
                SetupDiGetDeviceRegistryProperty(set, ref data, SpdrpFriendlyName,
                    out _, name, (uint)(name.Capacity * sizeof(char)), out _);
                found.Add(new(data.DevInst, name.ToString()));
            }

            if (found.Count != 1)
                throw new InvalidOperationException(
                    $"Expected exactly one present display adapter, found {found.Count}. Refusing an ambiguous device restart.");

            return found[0];
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
    }

    public static void Disable(uint devInst)
    {
        int result = CM_Disable_DevNode(devInst, 0);
        if (result != 0)
            throw new InvalidOperationException($"CM_Disable_DevNode failed with CONFIGRET {result}.");
    }

    public static void Enable(uint devInst)
    {
        int result = CM_Enable_DevNode(devInst, 0);
        if (result != 0)
            throw new InvalidOperationException($"CM_Enable_DevNode failed with CONFIGRET {result}.");
    }
}
