using System.Diagnostics;
using System.Text.RegularExpressions;
using BlenderRenderController.Abstractions;
using BlenderRenderController.Models;

namespace BlenderRenderController.Services;

public sealed record BlenderRunResult(int ExitCode, int? LastFrame, string? LastFrameLine);

public sealed class BlenderProcessRunner
{
    private static readonly Regex FrameRegex =
        new(@"render\s*\|\s*Fra:\s*(\d+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex SavedRegex =
        new(@"render\s*\|\s*Saved:\s*'(?<path>[^']+)'", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private readonly IRenderLogStore _logs;
    private readonly IRenderResultsStore _results;
    public BlenderProcessRunner(IRenderLogStore logs, IRenderResultsStore results)
    { _logs = logs; _results = results; }

    public async Task<BlenderRunResult> RunAsync(
        Guid jobId, RenderOptions p, int start, int end, CancellationToken ct)
    {
        var args = new[]
        {
            "--gpu-backend", p.GpuBackend,
            "-b", p.ScenePath,
            "-E", p.RenderEngine,
            "--python-expr", $"import bpy; s=bpy.context.scene; setattr(s.cycles if '{p.RenderEngine}' == 'CYCLES' else s.eevee, 'samples' if '{p.RenderEngine}' == 'CYCLES' else 'taa_render_samples', {p.MaxSamples})",
            "-s", start.ToString(),
            "-e", end.ToString(),
            "-o", p.OutputPattern,
            "-F", p.ImageFormat,
            "-a"
        };

        var psi = new ProcessStartInfo
        {
            FileName = p.BlenderExe,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var arg in args) psi.ArgumentList.Add(arg);

        _logs.Add(jobId, RenderLogKind.Runner,
            $"Command: \"{psi.FileName}\" {string.Join(" ", args.Select(Quote))}");

        using var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        int? lastFrame = null;
        string? lastFrameLine = null;
        var outputSync = new object();

        if (!process.Start())
            throw new InvalidOperationException("Blender process could not be started.");

        async Task InspectOutputLine(string line)
        {
            var frameMatch = FrameRegex.Match(line);
            if (frameMatch.Success && int.TryParse(frameMatch.Groups[1].Value, out var frame))
            {
                lock (outputSync)
                {
                    lastFrame = frame;
                    lastFrameLine = line;
                }
            }

            var savedMatch = SavedRegex.Match(line);
            if (savedMatch.Success)
            {
                var savedPath = savedMatch.Groups["path"].Value;
                try { await _results.AddAsync(p.ScenePath, savedPath, CancellationToken.None); }
                catch (Exception ex) { _logs.Add(jobId, RenderLogKind.Runner, $"[WARNING] Could not persist render result '{savedPath}': {ex.Message}"); }
            }
        }

        var stdout = PumpAsync(process.StandardOutput, jobId, InspectOutputLine, ct);
        var stderr = PumpAsync(process.StandardError, jobId, InspectOutputLine, ct);

        try
        {
            await process.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            throw;
        }

        await Task.WhenAll(stdout, stderr);
        _logs.Add(jobId, RenderLogKind.Runner,
            $"Blender exited with code {process.ExitCode}; last frame seen: {lastFrame?.ToString() ?? "none"}.");

        return new(process.ExitCode, lastFrame, lastFrameLine);
    }

    private async Task PumpAsync(
        StreamReader reader, Guid jobId, Func<string, Task>? inspect, CancellationToken ct)
    {
        while (await reader.ReadLineAsync(ct) is { } line)
        {
            _logs.Add(jobId, RenderLogKind.Blender, line);
            if (inspect is not null) await inspect(line);
        }
    }

    private static string Quote(string value)
        => value.Contains(' ') ? $"\"{value}\"" : value;
}
