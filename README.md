# Blender Render Controller (.NET 8 / .NET 10)

<p align="center">
    <img src="img/Welcome.png" width="75%" alt="Welcome-Image">
</p>

A user-friendly web-interface implementation of key Blender workspace patterns, rewritten in HTML, CSS/SCSS and JavaScript, backed by an ASP.NET Core MVC background-rendering component. It provides a Blender-inspired Welcome screen, render configuration and monitoring, GPU/system diagnostics, and a render-results browser. The UI is intentionally browser-based; Blender itself runs as a background process.

## Administrative privileges and GPU recovery

Normal rendering, reading/writing the user's LocalAppData settings and results, and launching `blender.exe` do not inherently require Administrator privileges. Administrative privileges are only needed by the optional Windows display-adapter recovery path when it disables and re-enables a display device after a suspected driver failure. That operation uses Windows Configuration Manager APIs and requires an identity with device-management rights. If you do not use an Intel Arc driver (or do not want automatic display-adapter recovery), omit or replace `IGpuRecoveryService` and do not enable the recovery workflow; the ordinary background renderer and web interface can run without elevation. Running elevated is not a general requirement for the controller.

## Included

- Render parameters are model properties and can be overridden per request from the web UI/API.
- A lightweight JSON document store remembers one record per scene in `%LOCALAPPDATA%/AspNetCoreRenderController/render-runs.json` (no external database or NuGet provider required).
- Path suggestions and scene-specific start-frame, end-frame, and sample choices are populated from saved render history.
- One background worker serializes render jobs.
- Chunk generation, retry count/delay, output-file resume, overwrite mode.
- Blender stdout and stderr are captured line-by-line into the in-memory `Blender` log stream.
- Runner orchestration messages are stored separately as `Runner`; system-load diagnostics are emitted through `ILogger` at `Debug` level.
- Blender's `render | Fra: N` output is parsed to remember the last frame seen.
- On a Blender failure, a separate D3D11 probe process is run with a hard timeout.
- If the probe fails or times out, the service identifies the present display-class PnP devices and refuses to restart unless exactly one is found.
- Driver disable/enable uses Windows Configuration Manager P/Invoke; no PowerShell or external device-management executable.

<p align="center">
    <img src="img/Render Results.png" width="75%" alt="Render-Results">
</p>

## Run

1. Build with a .NET 8 or .NET 10 SDK (Windows is required for GPU recovery and Windows-specific GPU diagnostics).
2. Edit `appsettings.json`.
3. Select the framework when running or publishing this multi-targeted project, for example `dotnet run --framework net8.0` or `dotnet run --framework net10.0`.
4. Run without elevation for ordinary rendering. Elevation is needed only if the optional GPU recovery implementation must disable/enable a Windows display adapter.
4. `POST /Render/start` with a JSON `RenderRequest` (the MVC page does this when its Render button is pressed).
5. Poll `GET /Render/jobs/{id}` and `GET /Render/jobs/{id}/logs?kind=Blender` or `?kind=Runner`.

For a published deployment, publish an apphost executable (`UseAppHost=true`) so the GPU probe can relaunch the same application as a child process.

<p align="center">
    <img src="img/Render.png" width="75%" alt="Render-Image">
</p>

## Important engineering notes

### GPU health detection is a probe, not a definitive Intel-driver diagnosis

The D3D11 probe tests whether Windows can create a hardware D3D11 device. It is intentionally isolated in a child process because a vendor driver call can hang in native code; a timed-out managed task cannot safely abort that call. A failed probe can also indicate another graphics initialization problem, not exclusively an Intel Arc driver hang. For production, correlate this with Windows System event log TDR events (commonly Display event 4101) and the PnP device problem state before automatically restarting.

### Device selection

The native recovery code enumerates present devices in the Display device class and only proceeds when exactly one is found. This is deliberately fail-closed. If the machine later has multiple display adapters (including virtual adapters), replace this selection rule with an explicit configured PnP instance ID or hardware ID for the Intel Arc device. Do not select an arbitrary first adapter.

### Privileges and service sessions

Disabling/enabling a display adapter requires administrative privileges and can disrupt the active desktop, remote display, or render session. Keep the application unelevated when using ordinary rendering only. If enabling Intel Arc driver recovery, run the recovery component under an identity with device-management rights and test it locally before enabling automatic recovery on a production render node.

### Resume semantics

Like the Python version, this checks only whether the expected output file exists. It does not validate PNG integrity. The last logged frame is retried inclusively because the image may have been interrupted before it was fully written. A stronger production implementation should validate image headers/decoding and ideally render to a temporary filename before atomic rename.

### Render history document

The history file is stored under the identity running the ASP.NET Core process:

```text
%LOCALAPPDATA%\AspNetCoreRenderController\render-runs.json
```

It is a human-readable JSON array. A record is unique by its `Scene` path (case-insensitive, appropriate for Windows paths). Running that scene again updates its executable and output pattern and moves the scene record to index zero. The `startFrames`, `endFrames`, and `samples` arrays keep unique values in insertion order; a repeated value is moved to the end of its array. The last array value is the selected value on page load. If the scene has no saved frame or sample values, the corresponding defaults come from `appsettings.json`. A render submission is saved to history before it is queued.

Example:

```json
[
  {
    "BlenderExecutable": "C:/Program Files/Blender Foundation/Blender 5.2/blender.exe",
    "Scene": "C:/Blender/Scenes/Scene.blend",
    "OutputPattern": "C:/Blender-Output/Project-Name/Project-Name_v28_1280x720_####",
    "startFrames": [825, 9],
    "endFrames": [1025, 1250],
    "samples": [256, 512]
  }
]
```

### Differences and limitations versus the Python source

- The source script's `run_blender_streaming` returns three values, while its caller unpacks only two. This C# implementation uses a typed result and avoids that mismatch.
- Blender output is retained in bounded in-memory logs; the runner stream is separate.
- Runner orchestration messages are appended to the configured `LogFile`; Blender console output remains in the bounded in-memory log stream only. File-write failures do not terminate rendering.
- The controller exposes JSON endpoints and Razor views for rendering and browsing saved render results.
- A failed Blender process does not automatically prove the GPU driver crashed. Recovery is attempted only when the independent probe also fails.
- This is a starting implementation, not a substitute for testing the exact Intel driver, Blender build, Windows version, and service identity on the target machine.

## API example

```http
POST /Render/start
Content-Type: application/json

{
  "blenderExe": "O:/Program Files/Blender Foundation/Blender 5.2/blender.exe",
  "scenePath": "F:/Blender/Scenes/Soccer-Field/Soccer-Field.blend",
  "outputPattern": "O:/Blender-Output/Project-Name-Folder/Project-Name_v28_1280x720_####",
  "outputExtension": ".png",
  "framePadding": 4,
  "frameStart": 878,
  "frameEnd": 1078,
  "chunkSize": 64,
  "maxSamples": 256,
  "renderEngine": "BLENDER_EEVEE",
  "imageFormat": "PNG",
  "maxRetries": 3,
  "retryDelaySeconds": 10,
  "gpuBackend": "vulkan",
  "overwrite": false
}
```

## Background jobs, Stop, and scene-specific settings

- Render jobs are registered in a process-wide `ConcurrentDictionary`-backed job state service. Their cancellation tokens are owned by that service, not by the HTTP request. Closing a tab or navigating away therefore does not cancel a queued or running render.
- `POST /Render/jobs/{id}/stop` requests cancellation. The worker passes that token to the Blender process runner, which terminates Blender and its child process tree when cancellation is observed.
- `GET /Render/running` returns a snapshot of queued and running jobs. The Properties panel refreshes this list periodically, so another browser window can monitor and stop jobs started elsewhere.
- `render-runs.json` is now keyed by `Scene` (case-insensitive path comparison). A render updates the existing scene record instead of creating another record. `startFrames`, `endFrames`, and `samples` retain unique values in insertion order; a repeated value is moved to the end. The most recently used value is the last array item and is selected on page load.
- `MaxSamples` is configured in `BlenderRender:MaxSamples` in `appsettings.json` (default 256). A scene with no saved sample choice uses that default. The value is applied through Blender's `--python-expr` option after the scene file and selected render engine are loaded: Cycles uses `scene.cycles.samples`, while EEVEE uses `scene.eevee.taa_render_samples`.


## System-load monitoring

`SystemLoadsRecordingService` is registered as a **Singleton** because it keeps
thread-safe, per-render snapshots that can be read by every browser window. It
samples only while a browser holds the recording endpoint open and while the
corresponding Blender process scope is active. Closing the page aborts that
browser's request; the Stop action cancels the render process token; Blender
process exit ends the current recording interval. None of these browser
monitoring operations owns or cancels the render job itself.

The recorder takes two captures approximately 2.5 seconds apart and reports their rolling average. CPU usage uses Windows `GetSystemTimes` on Windows and a platform-specific or process-based fallback elsewhere. GPU utilization and dedicated VRAM are read from Windows GPU performance counters (with a WMI fallback) or Linux DRM sysfs where exposed. Unsupported GPU/VRAM metrics are reported as `n/a`, not as a misleading zero. Diagnostics are written at `Debug` level.

The controller exposes `POST /Render/jobs/{id}/system-loads/record` as the
long-lived browser-controlled recorder and `GET /Render/jobs/{id}/system-loads`
for the latest snapshot. The JavaScript attaches to an already-running job when
a new browser window opens. A `beforeunload` confirmation is installed while a
render is active and removed when it completes.

## Registering from another ASP.NET Core project

The dependency registrations are grouped in `Extensions/ServiceCollectionExtensions.cs`:

```csharp
builder.Services.AddBlenderRenderController(builder.Configuration);
// The project copies its wwwroot assets to build/publish output.
// The external host must still enable static-file middleware.
app.UseStaticFiles();
app.MapControllers();
app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Welcome}/{action=Index}/{id?}");
```

This registers the MVC controller assembly, `RenderOptions`, the JSON history
store, in-memory log store, render queue and state, GPU recovery, process runner,
background render worker, and singleton system-load recorder. The host still needs to map MVC controllers and enable static files. The sample application starts at the Welcome screen.


## Render diagnostics and result browser

- The project multi-targets **.NET 8 (`net8.0`) and .NET 10 (`net10.0`)**. Both target frameworks are built from the same source.
- CPU/GPU diagnostics sample two states over a rolling five-second interval and log at `Debug` level. GPU utilization uses Windows GPU Engine PDH counters with a WMI 3D-engine fallback; dedicated VRAM usage uses GPU Adapter Memory counters with a WMI fallback. Linux uses DRM sysfs when the driver exposes `gpu_busy_percent` and `mem_info_vram_used`. Unsupported metrics are shown as `n/a` rather than a misleading `0%`. CPU falls back to process CPU utilization when system-wide counters are unavailable.
- The diagnostics endpoint is held open only while the browser is connected and the active Blender process is alive.
- Blender's `render | Saved: '...'` output is parsed and stored in memory and `%LOCALAPPDATA%\AspNetCoreRenderController\render-results.json`. The JSON document contains an `ArrayOfScenes` array; each scene entry has `Scene` and `RenderResults`. Repeated result paths are moved to the end of that scene's list. JSON serialization escapes Windows path separators correctly.
- `/RenderResults` displays the recorded images/videos with a scene selector, preview list and image-editor-style viewport.
- The browser console keeps at most 8,000 visible log lines and does not auto-scroll when new output arrives.

External host registration remains:

```csharp
builder.Services.AddBlenderRenderController(builder.Configuration);
// The project copies its wwwroot assets to build/publish output.
// The external host must still enable static-file middleware.
app.UseStaticFiles();
app.MapControllers();
app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Welcome}/{action=Index}/{id?}");
```

## Static assets and external hosting

Razor pages reference `wwwroot/css/render-site.css` and `wwwroot/js/render-site.js`. SCSS source is organized under `wwwroot/css/`; rebuild the bundle from the project directory with:

```bash
npm install
npx sass wwwroot/css/render-index.scss wwwroot/css/render-site.css
```

`AddBlenderRenderController(configuration)` registers MVC application parts and controller/background services, but an external ASP.NET Core host must also enable static files with `app.UseStaticFiles()`. The project marks its `wwwroot` content for copying to both build output and publish output, including when it is referenced by another project. This ensures the CSS and JavaScript files are present for the host's static-file middleware. Prefer the external host's normal `wwwroot` as its web root; avoid hardcoding a path into this dependency's `bin` directory, especially for published deployments.

User-specific settings are stored at `%LOCALAPPDATA%/AspNetCoreRenderController/application-settings.json`; the last valid Blender executable path is reused by the Render page.

## Welcome screen and application settings

The application starts at `/Welcome` (and redirects `/` there). The Welcome screen checks a selected Blender executable by verifying that the file exists and successfully launching it with `--version` under an eight-second timeout. A successful check stores the path in `%LOCALAPPDATA%/AspNetCoreRenderController/application-settings.json`:

```json
{
  "ApplicationSettings": {
    "LastBlenderExePath": "C:\\Program Files\\Blender Foundation\\Blender 5.2\\blender.exe"
  }
}
```

The Render page uses that path only when it still exists; otherwise it falls back to the render history or `appsettings.json`. A render job that completes successfully updates the same setting with its executable path. The Welcome page displays the executing assembly version and the scene/project keys already recorded in `render-results.json`.

## Blend Explorer and importing existing render outputs

The Render Results page includes an **Open a scene** control. Its Blend Explorer
is backed by the dedicated `BlendExplorerController` and `BlendExplorerService`:

- The explorer lists directories and `.blend` files only. It never accepts an
  arbitrary file type from the browser.
- Server-side validation checks the extension, existence, normalized path,
  restricted operating-system directories, and reparse points/symlinks. Windows
  system/application directories and common Linux system roots are excluded.
  Hidden/system entries and symbolic links are not listed.
- The explorer starts at fixed/removable Windows drives, or the user's home and
  common mounted-volume locations on Linux/macOS. Browsing is performed by the
  server process, so the web application's account must have read access to the
  selected directories.
- When a `.blend` file is selected, the application launches the configured
  Blender executable in background mode with `--disable-autoexec`, loads the
  project, and asks Blender's Python API for
  `bpy.path.abspath(bpy.context.scene.render.filepath)`. The process has a
  two-minute timeout and its stdout/stderr are drained asynchronously. While
  Blender reads the file, the explorer cannot be closed and the browser shows
  a refresh/leave confirmation; both restrictions are removed when the read
  finishes or fails.
- C# does not read the `.blend` bytes into memory or parse the entire binary
  file. Blender itself must deserialize the project to evaluate its active
  scene. The application then enumerates supported render image/video files
  in the resolved output directory (matching the configured filename prefix
  when present) and records them under the selected `.blend` scene key in
  `%LOCALAPPDATA%/AspNetCoreRenderController/render-results.json`. The batch
  update persists the JSON once rather than rewriting it for every file.

The explorer starts within explicit user/mounted roots (rather than accepting arbitrary
server paths): fixed/removable drives on Windows, and the user's home plus common
mount points on Linux/macOS. Navigation cannot escape those roots. The explorer
is intentionally limited to browsing and selecting `.blend` projects. It does not provide upload, download, delete, rename, or arbitrary
file-open operations. Its directory policy is a deny-list for common OS paths;
production deployments should additionally run the web host under a dedicated
least-privilege account and constrain access with OS filesystem permissions.

The explorer's client code is `wwwroot/js/blend-explorer.js`; its SCSS is
`wwwroot/css/results/blend-explorer.scss`, included by `wwwroot/css/render-index.scss`.
Rebuild the combined stylesheet from the project directory with:

```bash
npm install
npx sass wwwroot/css/render-index.scss wwwroot/css/render-site.css
```
