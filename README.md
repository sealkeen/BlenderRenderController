# Blender Render Controller

\<img src="AngularApp/public/favicon.ico" align="left" width="42" height="42" alt="Blender Render Controller icon" />

A browser-based Blender rendering workspace. The **front end is an Angular application** and the **server side is a C# ASP.NET Core application** that manages Blender background processes, render jobs, diagnostics, and output files.

It provides a Blender-inspired Welcome screen, render configuration and monitoring, and a Render Results browser. Blender runs on the server machine; users control it through the web UI.

\<br clear="left" />

\<p align="center">
&#x20;   \<img src="img/Welcome.png" width="75%" alt="Welcome screen">
\</p>

---

## Project status

**Current stage:** Core application and rendering workflow implemented; ongoing development of output browsing, explorer usability, and infrastructure refinements.

| Area                                 | Status              | Description                                                       |
| ------------------------------------ | ------------------- | ----------------------------------------------------------------- |
| ASP.NET Core backend                 | Implemented         | Controllers, services, configuration, and application hosting     |
| Angular frontend                     | Implemented         | Welcome, Render, and Render Results workspaces                    |
| Blender process integration          | Implemented         | Background Blender execution and render configuration             |
| Render job management                | Implemented         | Job queue, status tracking, cancellation, and history             |
| System diagnostics                   | Implemented         | CPU/GPU monitoring, VRAM reporting, and diagnostic logs           |
| Render workspace                     | Implemented         | Render configuration, job monitoring, and system-load display     |
| Scene-based results                  | Implemented         | Scene selection, pagination, media previews                       |
| Blend Explorer                       | Implemented         | Browse permitted locations and import `.blend` projects           |
| Folder Explorer                      | Implemented         | Browse and import existing render-output folders                  |
| Folder-based results                 | Implemented         | Select imported output folders and browse their results           |
| Shared explorer architecture         | Implemented         | Reusable explorer state and common modal styling                  |
| Explorer scrolling and responsive UI | Refinement          | Scroll-container behavior and selection styling are being refined |
| Scene/folder catalog independence    | Verification needed | Ensure switching to folder mode does not empty the scene selector |
| Deployment and host integration      | Supported           | Can be registered in another ASP.NET Core host                    |

The application is functional as a local rendering workspace. The remaining work is primarily refinement, verification, and extending the rendering/output-management workflow.

## Architecture

- **Angular UI (`AngularApp/`)** — Welcome, Render, and Render Results workspaces; routing; forms; live job monitoring; result previews; and Blend/Folder Explorer components.
- **ASP.NET Core (`Controllers/`, `Services/`)** — JSON APIs, job queue and background worker, Blender process execution, history/settings persistence, GPU/system diagnostics, and media delivery.
- **Blender** — launched as a background process by the C# backend. The backend can pass Blender Python expressions to configure render settings or query scene output information; the application itself is not a Python web application.

Angular is built into `wwwroot/angular/` and served by ASP.NET Core static-file middleware. The shared workspace styling is served from `wwwroot/css/render-site.css`.

\<p align="center">     \<img src="img/Render.png" width="75%" alt="Render workspace"> \</p>

## Main features

### Rendering

- Configure Blender executable, `.blend` scene, output pattern, frame range, render engine, GPU backend, samples, chunk size, and retry settings.
- Submit background render jobs.
- Jobs continue if the browser is closed; reconnecting to the Render workspace discovers active jobs.
- View Blender, runner, and GPU-recovery logs.
- Stop queued or running jobs.
- Remember scene-specific frame and sample choices in JSON history.

### System diagnostics

- Monitor CPU utilization and GPU utilization.
- Report dedicated VRAM where the operating system and driver expose those metrics.
- Retrieve system-load snapshots associated with render jobs.
- Record diagnostic information from Blender execution and GPU recovery operations.

### Render Results

\<p align="center">     \<img src="img/Render Results.png" width="75%" alt="Render Results workspace"> \</p>

The Render Results workspace supports two output sources:

**Scene-based results**

- Browse render results recorded by the application.
- Select a scene and inspect its output files.
- Navigate results using pagination.
- Preview images and videos in the results viewport.

**Folder-based results**

- Browse permitted server directories using Folder Explorer.
- Import an existing render-output directory.
- Select an imported folder independently of the scene-based result source.
- Browse and preview supported output files.
- Access media through the folder-specific media endpoint.

### Blend Explorer

- Browse permitted server locations.
- Display directories and `.blend` projects.
- Select and import Blender projects.
- Ask Blender to inspect the selected project and retrieve its render-output information.

### Folder Explorer

- Reuse the shared explorer infrastructure.
- Browse directories without displaying `.blend` files.
- Select an output directory and import supported render results.
- Keep folder navigation and import operations separate from the scene-project workflow.

Both explorers share the `ExplorerState<TListing>` implementation for directory navigation, loading state, selection, and request handling.

## Recent development work

The following summarizes the intermediate implementation work completed during development.

### Backend and rendering infrastructure

- Established the ASP.NET Core rendering backend and Angular frontend integration.
- Implemented Blender background-process execution and render-job management.
- Added job status, logs, cancellation, and system-load reporting.
- Added persistent application settings and render-run history.
- Implemented GPU/system diagnostics and the optional display-adapter recovery path.
- Added APIs for browsing and delivering recorded render media.

### Blend Explorer

- Implemented server-side browsing of permitted directories and `.blend` files.
- Added project import and Blender-based inspection of scene output information.
- Added selection-only support alongside the normal project-import workflow.
- Added safeguards for directory browsing and asynchronous navigation requests.

### Folder Explorer and Render Results

- Extended the explorer infrastructure to support different listing types.
- Implemented a folder-specific browsing endpoint and folder import workflow.
- Added output-folder discovery and folder selection in Render Results.
- Added folder-specific media delivery and preview URL handling.
- Integrated scene-based and folder-based result browsing into the same workspace.
- Refined selection sections and shared explorer styles.
- Improved the explorer's nested layout and scroll-container behavior.

### Current verification points

- Confirm that the scene selector retains its available scenes when folder-based results are selected. Scene catalog data should ideally remain independent of the currently selected result source.
- Verify that rapid switching between folders and scenes cannot allow an older asynchronous response to overwrite the latest selection.
- Test long directory listings in both explorers, including mouse-wheel, touchpad, and scrollbar interaction.
- Verify folder imports, pagination, image previews, and video previews with different output-directory structures.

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

| Endpoint                             | Purpose                                                          |
| ------------------------------------ | ---------------------------------------------------------------- |
| `GET /Welcome/data`                  | Welcome data and saved Blender executable                        |
| `POST /Welcome/check-blender`        | Verify Blender by running `blender.exe --version`                |
| `GET /Render/configuration`          | Render defaults, recent scene history, and active jobs           |
| `POST /Render/start`                 | Queue a render job                                               |
| `GET /Render/running`                | List queued and running jobs                                     |
| `GET /Render/jobs/{id}`              | Read job status                                                  |
| `GET /Render/jobs/{id}/logs`         | Read job logs                                                    |
| `POST /Render/jobs/{id}/stop`        | Request job cancellation                                         |
| `GET /Render/jobs/{id}/system-loads` | Read the latest system-load snapshot                             |
| `GET /RenderResults/data`            | Scene/folder result data, selected result, and paged output list |
| `GET /RenderResults/folders`         | List available imported render folders                           |
| `GET /RenderResults/media`           | Deliver scene-based recorded media                               |
| `GET /RenderResults/folder-media`    | Deliver folder-based recorded media                              |
| `/BlendExplorer/*`                   | Browse permitted locations and import `.blend` render outputs    |
| `GET /BlendExplorer/browse-folder`   | Browse directories for folder-based output selection             |
| `POST /BlendExplorer/import-folder`  | Import supported results from an output folder                   |

## Example render request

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

Blend Explorer lists directories and `.blend` files under its permitted roots. The backend validates paths, excludes common operating-system locations and reparse points/symlinks, and asks Blender to inspect the selected project.

Folder Explorer uses the permitted browsing roots to navigate output directories and import supported render files.

The explorers do not upload, delete, rename, or download project files. Run the web host under a dedicated least-privilege account and use operating-system filesystem permissions to constrain access.

## Notes and limitations

- Render jobs are owned by the backend job state/queue, not by the browser request. Closing a tab does not cancel a render.
- A failed Blender process does not by itself prove a GPU driver failure. The D3D11 probe is an additional signal, not a definitive diagnosis.
- Resume logic checks whether expected output files exist; it does not validate image integrity.
- GPU metrics and recovery capabilities depend on the operating system, driver, and execution privileges.
- Folder-based results depend on the output directory being accessible to the identity running the ASP.NET Core backend.
