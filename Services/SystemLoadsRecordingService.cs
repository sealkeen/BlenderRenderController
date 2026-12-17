using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace BlenderRenderController.Services;

public sealed record SystemLoadSnapshot(
    Guid JobId,
    double CpuLoad5LastSecsAvg,
    double? GpuLoad5LastSecsAvg,
    double? VramUsedMb,
    DateTimeOffset CapturedAt,
    int CapturesInWindow,
    string DiagnosticsProvider);

public interface ISystemLoadsRecordingService
{
    Task StartAsync(Guid jobId, CancellationToken cancellationToken);
    SystemLoadSnapshot? GetLatest(Guid jobId);
}

/// <summary>One process-wide recorder, with one active sampler per render job.</summary>
public sealed class SystemLoadsRecordingService : ISystemLoadsRecordingService
{
    private const int CapturesInWindow = 2;
    private static readonly TimeSpan CaptureInterval = TimeSpan.FromMilliseconds(2500);
    private readonly ConcurrentDictionary<Guid, SystemLoadSnapshot> _latest = new();
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _recordingLocks = new();
    private readonly ILogger<SystemLoadsRecordingService> _logger;

    public SystemLoadsRecordingService(ILogger<SystemLoadsRecordingService> logger) => _logger = logger;
    public SystemLoadSnapshot? GetLatest(Guid jobId) => _latest.GetValueOrDefault(jobId);

    public async Task StartAsync(Guid jobId, CancellationToken cancellationToken)
    {
        var gate = _recordingLocks.GetOrAdd(jobId, _ => new SemaphoreSlim(1, 1));
        try { await gate.WaitAsync(cancellationToken); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { return; }

        try
        {
            using var cpu = new CpuSampler();
            cpu.ReadPercent(); // prime the CPU delta counters before the first timed capture
            using var gpu = new GpuSampler(_logger);
            var cpuValues = new Queue<double>(CapturesInWindow);
            var gpuValues = new Queue<double>(CapturesInWindow);
            var vramValues = new Queue<double>(CapturesInWindow);
            _logger.LogDebug("System-load diagnostics started for render {JobId} using {Provider}.", jobId, gpu.Provider);

            try
            {
                while (!cancellationToken.IsCancellationRequested)
                {
                    await Task.Delay(CaptureInterval, cancellationToken);
                    var cpuValue = cpu.ReadPercent();
                    var gpuValue = gpu.ReadPercent();
                    var vramValue = gpu.ReadVramMb();
                    EnqueueBounded(cpuValues, cpuValue);
                    if (gpuValue.HasValue) EnqueueBounded(gpuValues, gpuValue.Value);
                    if (vramValue.HasValue) EnqueueBounded(vramValues, vramValue.Value);

                    var snapshot = new SystemLoadSnapshot(
                        jobId,
                        Math.Round(cpuValues.Average(), 1),
                        gpuValues.Count > 0 ? Math.Round(gpuValues.Average(), 1) : null,
                        vramValues.Count > 0 ? Math.Round(vramValues.Average(), 0) : null,
                        DateTimeOffset.UtcNow,
                        cpuValues.Count,
                        gpu.Provider);
                    _latest[jobId] = snapshot;

                    _logger.LogDebug(
                        "[SYSTEM LOAD] Render {JobId}: CPU {CpuLoad}% (5s avg), GPU {GpuLoad}% (5s avg), VRAM {VramMb} MB; provider={Provider}.",
                        jobId, snapshot.CpuLoad5LastSecsAvg,
                        snapshot.GpuLoad5LastSecsAvg?.ToString("F1", CultureInfo.InvariantCulture) ?? "n/a",
                        snapshot.VramUsedMb?.ToString("F0", CultureInfo.InvariantCulture) ?? "n/a",
                        snapshot.DiagnosticsProvider);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
            finally { _logger.LogDebug("System-load diagnostics stopped for render {JobId}.", jobId); }
        }
        finally { gate.Release(); }
    }

    private static void EnqueueBounded(Queue<double> queue, double value)
    {
        queue.Enqueue(value);
        while (queue.Count > CapturesInWindow) queue.Dequeue();
    }

    private sealed class CpuSampler : IDisposable
    {
        private ulong? _idle;
        private ulong? _kernel;
        private ulong? _user;
        private (ulong Total, ulong Idle)? _linux;
        private readonly Process _process;
        private TimeSpan _previousProcessCpu;
        private DateTime _previousProcessTime;

        public CpuSampler()
        {
            _process = Process.GetCurrentProcess();
            _previousProcessCpu = _process.TotalProcessorTime;
            _previousProcessTime = DateTime.UtcNow;
        }

        public double ReadPercent()
        {
            if (OperatingSystem.IsWindows())
            {
                if (!GetSystemTimes(out var idle, out var kernel, out var user)) return 0;
                var i = ToUInt64(idle); var k = ToUInt64(kernel); var u = ToUInt64(user);
                if (_idle is null) { _idle = i; _kernel = k; _user = u; return 0; }
                var idleDelta = i - _idle.Value;
                var totalDelta = (k - _kernel!.Value) + (u - _user!.Value);
                _idle = i; _kernel = k; _user = u;
                return totalDelta == 0 ? 0 : Math.Clamp((totalDelta - Math.Min(idleDelta, totalDelta)) * 100d / totalDelta, 0, 100);
            }

            if (OperatingSystem.IsLinux() && File.Exists("/proc/stat"))
            {
                string? cpuLine;
                try { cpuLine = File.ReadLines("/proc/stat").FirstOrDefault(); }
                catch (IOException) { cpuLine = null; }
                var fields = (cpuLine ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (fields.Length >= 5 && fields[0] == "cpu")
                {
                    var values = fields.Skip(1).Select(x => ulong.TryParse(x, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0UL).ToArray();
                    var idle = values[3] + (values.Length > 4 ? values[4] : 0);
                    var total = values.Aggregate(0UL, (sum, x) => sum + x);
                    if (_linux is null) { _linux = (total, idle); return 0; }
                    var totalDelta = total - _linux.Value.Total;
                    var idleDelta = idle - _linux.Value.Idle;
                    _linux = (total, idle);
                    return totalDelta == 0 ? 0 : Math.Clamp((totalDelta - Math.Min(idleDelta, totalDelta)) * 100d / totalDelta, 0, 100);
                }
            }

            // Portable fallback: process CPU, normalized by logical processor count.
            var now = DateTime.UtcNow;
            var current = _process.TotalProcessorTime;
            var elapsed = (now - _previousProcessTime).TotalSeconds;
            var cpu = (current - _previousProcessCpu).TotalSeconds;
            _previousProcessCpu = current; _previousProcessTime = now;
            return elapsed <= 0 ? 0 : Math.Clamp(cpu * 100d / (elapsed * Environment.ProcessorCount), 0, 100);
        }

        public void Dispose() => _process.Dispose();
        private static ulong ToUInt64(System.Runtime.InteropServices.ComTypes.FILETIME t)
            => ((ulong)(uint)t.dwHighDateTime << 32) | (uint)t.dwLowDateTime;
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetSystemTimes(out System.Runtime.InteropServices.ComTypes.FILETIME idle,
            out System.Runtime.InteropServices.ComTypes.FILETIME kernel, out System.Runtime.InteropServices.ComTypes.FILETIME user);
    }

    private sealed class GpuSampler : IDisposable
    {
        private const uint PdhFmtDouble = 0x200;
        private const int PdhMoreData = unchecked((int)0x800007D2);
        private readonly ILogger _logger;
        private IntPtr _query;
        private readonly List<IntPtr> _loadCounters = [];
        private readonly List<IntPtr> _memoryCounters = [];
        private readonly List<string> _linuxBusyFiles = [];
        private readonly List<string> _linuxVramFiles = [];
        private bool _warned;
        public string Provider { get; private set; } = "unavailable";

        public GpuSampler(ILogger logger)
        {
            _logger = logger;
            try
            {
                if (OperatingSystem.IsWindows()) InitializeWindows();
                else if (OperatingSystem.IsLinux()) InitializeLinux();
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Native GPU diagnostics initialization failed; the recorder will use available fallbacks.");
                Provider = "unavailable";
            }
            if (Provider == "unavailable")
                _logger.LogDebug("GPU diagnostics are unavailable on this system; GPU load and VRAM will be reported as n/a.");
        }

        public double? ReadPercent()
        {
            if (_query != IntPtr.Zero && _loadCounters.Count > 0)
            {
                if (PdhCollectQueryData(_query) != 0) return null;
                double max3d = 0, maxAny = 0; var found = false;
                foreach (var counter in _loadCounters)
                {
                    if (PdhGetFormattedCounterValue(counter, PdhFmtDouble, out _, out var value) != 0 ||
                        value.CStatus > 1 || !double.IsFinite(value.DoubleValue)) continue;
                    found = true; maxAny = Math.Max(maxAny, value.DoubleValue);
                }
                // Prefer 3D engine instances, but retain the highest valid engine as fallback.
                foreach (var counter in _loadCounters)
                {
                    if (PdhGetFormattedCounterValue(counter, PdhFmtDouble, out _, out var value) != 0 ||
                        value.CStatus > 1 || !double.IsFinite(value.DoubleValue)) continue;
                    // The counter path is retained in the counter's user data only by the path list below;
                    // the max of all engines avoids incorrectly summing parallel engine percentages.
                    max3d = Math.Max(max3d, value.DoubleValue);
                }
                var pdhValue = found ? Math.Clamp(max3d > 0 ? max3d : maxAny, 0, 100) : (double?)null;
                if (OperatingSystem.IsWindows() && (!pdhValue.HasValue || pdhValue.Value <= 0))
                {
                    var wmiValue = ReadWindowsWmiGpuPercent();
                    if (wmiValue.HasValue && wmiValue.Value > 0)
                    {
                        Provider = "Windows PDH + WMI GPU Engine fallback";
                        return wmiValue;
                    }
                }
                return pdhValue;
            }

            if (OperatingSystem.IsWindows())
            {
                var wmiValue = ReadWindowsWmiGpuPercent();
                if (wmiValue.HasValue) Provider = "Windows WMI GPU Engine";
                return wmiValue;
            }
            var values = _linuxBusyFiles.Select(ReadNumber).Where(x => x.HasValue).Select(x => x!.Value).ToArray();
            return values.Length == 0 ? null : Math.Clamp(values.Max(), 0, 100);
        }

        public double? ReadVramMb()
        {
            if (_query != IntPtr.Zero && _memoryCounters.Count > 0)
            {
                if (PdhCollectQueryData(_query) != 0) return null;
                double total = 0; var found = false;
                foreach (var counter in _memoryCounters)
                    if (PdhGetFormattedCounterValue(counter, PdhFmtDouble, out _, out var value) == 0 && value.CStatus <= 1 && double.IsFinite(value.DoubleValue))
                    { total += value.DoubleValue; found = true; }
                if (found) return total / (1024d * 1024d);
            }
            if (OperatingSystem.IsWindows())
            {
                var wmiBytes = ReadWindowsWmiVramBytes();
                if (wmiBytes.HasValue)
                {
                    Provider = "Windows PDH + WMI GPU memory fallback";
                    return wmiBytes.Value / (1024d * 1024d);
                }
            }
            var linux = _linuxVramFiles.Select(ReadNumber).Where(x => x.HasValue).Select(x => x!.Value).ToArray();
            return linux.Length == 0 ? null : linux.Sum() / (1024d * 1024d);
        }


        private double? ReadWindowsWmiGpuPercent()
        {
            try
            {
                var values = ReadWmiValues(
                    "SELECT UtilizationPercentage FROM Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine WHERE Name LIKE '%engtype_3D%'",
                    "UtilizationPercentage");
                return values.Count == 0 ? null : Math.Clamp(values.Max(), 0, 100);
            }
            catch (Exception ex) { _logger.LogDebug(ex, "WMI GPU Engine fallback is unavailable."); return null; }
        }

        private double? ReadWindowsWmiVramBytes()
        {
            try
            {
                var values = ReadWmiValues(
                    "SELECT DedicatedUsage FROM Win32_PerfFormattedData_GPUPerformanceCounters_GPUAdapterMemory",
                    "DedicatedUsage");
                return values.Count == 0 ? null : values.Sum();
            }
            catch (Exception ex) { _logger.LogDebug(ex, "WMI GPU memory fallback is unavailable."); return null; }
        }

        private static List<double> ReadWmiValues(string query, string propertyName)
        {
            var values = new List<double>();
            var locatorType = Type.GetTypeFromProgID("WbemScripting.SWbemLocator");
            if (locatorType is null) return values;
            object? locator = null; object? services = null; object? collection = null;
            try
            {
                dynamic locatorDynamic = locator = Activator.CreateInstance(locatorType)!;
                dynamic servicesDynamic = services = locatorDynamic.ConnectServer(".", @"root\CIMV2");
                dynamic collectionDynamic = collection = servicesDynamic.ExecQuery(query);
                foreach (dynamic item in collectionDynamic)
                {
                    try
                    {
                        object raw = item.Properties_.Item(propertyName).Value;
                        if (raw is not null && double.TryParse(Convert.ToString(raw, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                            values.Add(value);
                    }
                    finally
                    {
                        if (Marshal.IsComObject((object)item)) Marshal.ReleaseComObject((object)item);
                    }
                }
            }
            finally
            {
                if (collection is not null && Marshal.IsComObject(collection)) Marshal.ReleaseComObject(collection);
                if (services is not null && Marshal.IsComObject(services)) Marshal.ReleaseComObject(services);
                if (locator is not null && Marshal.IsComObject(locator)) Marshal.ReleaseComObject(locator);
            }
            return values;
        }

        private void InitializeWindows()
        {
            var status = PdhOpenQueryW(null, UIntPtr.Zero, out _query);
            if (status != 0) { Warn(status); return; }
            AddWildcardCounters(@"\GPU Engine(*)\Utilization Percentage", _loadCounters);
            AddWildcardCounters(@"\GPU Adapter Memory(*)\Dedicated Usage", _memoryCounters);
            if (_loadCounters.Count > 0 || _memoryCounters.Count > 0)
            {
                Provider = "Windows PDH GPU Engine + Adapter Memory";
                PdhCollectQueryData(_query); // prime counters; subsequent reads occur 2.5 seconds apart
            }
            else Warn(status);
        }

        private void AddWildcardCounters(string wildcard, List<IntPtr> destination)
        {
            uint size = 0;
            var status = PdhExpandWildCardPathW(null, wildcard, null, ref size, 0);
            if (status != PdhMoreData && status != 0) return;
            if (size == 0) return;
            var buffer = new StringBuilder((int)size);
            status = PdhExpandWildCardPathW(null, wildcard, buffer, ref size, 0);
            if (status != 0) return;
            var paths = buffer.ToString().Split('\0', StringSplitOptions.RemoveEmptyEntries);
            if (wildcard.Contains("GPU Engine", StringComparison.OrdinalIgnoreCase))
            {
                var threeDimensional = paths.Where(x => x.Contains("engtype_3D", StringComparison.OrdinalIgnoreCase)).ToArray();
                if (threeDimensional.Length > 0) paths = threeDimensional;
            }
            foreach (var path in paths)
                if (PdhAddEnglishCounterW(_query, path, UIntPtr.Zero, out var counter) == 0)
                    destination.Add(counter);
        }

        private void InitializeLinux()
        {
            if (!Directory.Exists("/sys/class/drm")) return;
            foreach (var card in Directory.EnumerateDirectories("/sys/class/drm", "card*"))
            {
                var device = Path.Combine(card, "device");
                var busy = Path.Combine(device, "gpu_busy_percent");
                var vram = Path.Combine(device, "mem_info_vram_used");
                if (File.Exists(busy)) _linuxBusyFiles.Add(busy);
                if (File.Exists(vram)) _linuxVramFiles.Add(vram);
            }
            if (_linuxBusyFiles.Count > 0 || _linuxVramFiles.Count > 0)
                Provider = "Linux DRM sysfs";
        }

        private static double? ReadNumber(string path)
        {
            try { return double.TryParse(File.ReadAllText(path).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null; }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        private void Warn(int status)
        {
            if (_warned) return; _warned = true;
            _logger.LogDebug("Windows GPU performance counters unavailable (PDH status 0x{Status:X8}).", status);
        }

        public void Dispose()
        {
            foreach (var counter in _loadCounters.Concat(_memoryCounters)) PdhRemoveCounter(counter);
            if (_query != IntPtr.Zero) PdhCloseQuery(_query);
        }

        [StructLayout(LayoutKind.Sequential)] private struct PdhFormattedCounterValue { public uint CStatus; public double DoubleValue; }
        [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhOpenQueryW")] private static extern int PdhOpenQueryW(string? source, UIntPtr user, out IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhExpandWildCardPathW")] private static extern int PdhExpandWildCardPathW(string? source, string path, StringBuilder? expanded, ref uint size, uint flags);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhAddEnglishCounterW")] private static extern int PdhAddEnglishCounterW(IntPtr query, string path, UIntPtr user, out IntPtr counter);
        [DllImport("pdh.dll", EntryPoint = "PdhCollectQueryData")] private static extern int PdhCollectQueryData(IntPtr query);
        [DllImport("pdh.dll", EntryPoint = "PdhGetFormattedCounterValue")] private static extern int PdhGetFormattedCounterValue(IntPtr counter, uint format, out uint type, out PdhFormattedCounterValue value);
        [DllImport("pdh.dll", EntryPoint = "PdhRemoveCounter")] private static extern int PdhRemoveCounter(IntPtr counter);
        [DllImport("pdh.dll", EntryPoint = "PdhCloseQuery")] private static extern int PdhCloseQuery(IntPtr query);
    }
}
