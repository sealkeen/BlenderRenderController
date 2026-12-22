# Blender Render Controller

<p align="center">
    <img src="img/Welcome.png" width="75%" alt="Welcome-Image">
</p>

A browser-based Blender rendering workspace. The **front end is an Angular application** and the **server side is a C# ASP.NET Core application** that manages Blender background processes, render jobs, diagnostics, and output files.

It provides a Blender-inspired Welcome screen, render configuration and monitoring, and a Render Results browser. Blender runs on the server machine; users control it through the web UI.

## Architecture

- **Angular UI (`AngularApp/`)** — Welcome, Render, and Render Results workspaces; routing; forms; live job monitoring; result previews; and Blend Explorer.
- **ASP.NET Core (`Controllers/`, `Services/`)** — JSON APIs, job queue and background worker, Blender process execution, history/settings persistence, GPU/system diagnostics, and media delivery.
- **Blender** — launched as a background process by the C# backend. The backend can pass Blender Python expressions to configure render settings or query scene output information; the application itself is not a Python web application.

Angular is built into `wwwroot/angular/` and served by ASP.NET Core static-file middleware. The shared workspace styling is served from `wwwroot/css/render-site.css`.

<p align="center">
    <img src="img/Render.png" width="75%" alt="Render-Image">
</p>

## Main features

- Configure Blender executable, `.blend` scene, output pattern, frame range, render engine, GPU backend, samples, chunk size, and retry settings.
- Submit background render jobs. Jobs continue if the browser is closed; reconnecting to the Render workspace discovers active jobs.
- View Blender, runner, and GPU-recovery logs; stop queued or running jobs.
- Monitor CPU utilization, GPU utilization, and dedicated VRAM where the operating system and driver expose those metrics.
- Remember scene-specific frame and sample choices in JSON history.
- Browse recorded image/video outputs with scene selection, pagination, previews, and a larger viewport.
- Import existing render outputs from a selected `.blend` file using the Blend Explorer.

<p align="center">
    <img src="img/Render Results.png" width="75%" alt="Render-Results">
</p>

## Run locally

Requirements:
- .NET 8 or .NET 10 SDK.
- Node.js 22.22.3 or newer (or a supported newer LTS release) and npm for Angular 22.
- Blender installed on the machine that runs the ASP.NET Core backend.

From the project directory:

```powershell
cd AngularApp
npm ci
npm run build
cd ..
dotnet run --framework net10.0
```

Use `net8.0` instead if desired. The `.csproj` also invokes the Angular production build as part of an MSBuild build and copies the generated assets into build/publish output. If dependencies are not installed, it runs `npm ci` first.

The application opens at `/Welcome`. The Angular routes are `/Welcome`, `/Render`, and `/RenderResults`. ASP.NET Core serves the Angular shell and the JSON APIs.

To rebuild the shared SCSS stylesheet separately:

```bash
npm install
npm run build:css
```

The root `package.json` contains this Sass task; Angular's separate package manifest is `AngularApp/package.json`.

## Backend endpoints

| Endpoint | Purpose |
|---|---|
| `GET /Welcome/data` | Welcome data and saved Blender executable |
| `POST /Welcome/check-blender` | Verify Blender by running `blender.exe --version` |
| `GET /Render/configuration` | Render defaults, recent scene history, and active jobs |
| `POST /Render/start` | Queue a render job |
| `GET /Render/running` | List queued and running jobs |
| `GET /Render/jobs/{id}` | Read job status |
| `GET /Render/jobs/{id}/logs` | Read job logs |
| `POST /Render/jobs/{id}/stop` | Request job cancellation |
| `GET /Render/jobs/{id}/system-loads` | Read the latest system-load snapshot |
| `GET /RenderResults/data` | Scene list, selected result, and paged output list |
| `GET /RenderResults/media` | Deliver a recorded image or video |
| `/BlendExplorer/*` | Browse permitted locations and import `.blend` render outputs |

A render request uses JSON. Example:

```json
{
  "blenderExe": "C:/Program Files/Blender Foundation/Blender 5.2/blender.exe",
  "scenePath": "F:/Blender/Scenes/Scene.blend",
  "outputPattern": "F:/Blender-Output/Scene/Scene_####",
  "outputExtension": ".png",
  "framePadding": 4,
  "frameStart": 1,
  "frameEnd": 120,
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

## Data and diagnostics

User-specific JSON files are stored under:

```text
%LOCALAPPDATA%/AspNetCoreRenderController/
    application-settings.json
    render-runs.json
    render-results.json
```

The paths are relative to the identity running ASP.NET Core. Render history is keyed by scene path; the latest frame and sample choices are restored when that scene is selected.

CPU metrics use Windows system counters with fallbacks where available. GPU utilization and dedicated VRAM use Windows performance counters/WMI or Linux DRM sysfs when exposed. Unsupported metrics are shown as `n/a`.

The optional Windows display-adapter recovery path uses Windows Configuration Manager APIs to disable and re-enable a display device after a failed isolated D3D11 probe. **This recovery operation requires administrative/device-management privileges** and can disrupt the active desktop or remote session. Ordinary rendering and the web UI do not inherently require elevation. Disable or replace `IGpuRecoveryService` if automatic adapter recovery is not wanted.

## Use from another ASP.NET Core host

The project registers its controllers and services through:

```csharp
builder.Services.AddBlenderRenderController(builder.Configuration);

app.UseStaticFiles();
app.MapControllers();
app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Welcome}/{action=Index}/{id?}");
```

The consuming host must provide its own configuration and authentication policy. The host must also have filesystem access to the Blender executable, scene files, and output directories. For a published render node, use an apphost executable (`UseAppHost=true`) if the optional GPU probe needs to relaunch the application as a child process.

## Blend Explorer safety

Blend Explorer lists directories and `.blend` files under its permitted roots. The backend validates paths, excludes common operating-system locations and reparse points/symlinks, and asks Blender to inspect the selected project. It does not upload, delete, rename, or download project files. Run the web host under a dedicated least-privilege account and use operating-system filesystem permissions to constrain access.

## Notes

- Render jobs are owned by the backend job state/queue, not by the browser request. Closing a tab does not cancel a render.
- A failed Blender process does not by itself prove a GPU driver failure. The D3D11 probe is an additional signal, not a definitive diagnosis.
- Resume logic checks whether expected output files exist; it does not validate image integrity.
