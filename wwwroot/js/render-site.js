(() => {
            const form = document.getElementById('renderForm');
            if (!form) return;
            const renderButton = document.getElementById('renderButton');
            const stopButton = document.getElementById('stopButton');
            const runningRenders = document.getElementById('runningRenders');
            const runningCount = document.getElementById('runningCount');
            const consoleElement = document.getElementById('console');
            const consoleDot = document.getElementById('consoleDot');
            const consoleMode = document.getElementById('consoleMode');
            const jobStatus = document.getElementById('jobStatus');
            const systemLoadStatus = document.getElementById('systemLoadStatus');
            let activeJobId = null;
            let pollHandle = null;
            let lastLogKey = null;
            let jobFinished = false;
            let loadMonitorController = null;
            let loadMonitorTask = null;
            let refreshConfirmationMounted = false;
            let pageLeaving = false;

            const refreshConfirmation = event => {
                if (!activeJobId || jobFinished) return;
                event.preventDefault();
                event.returnValue = 'A Blender render is still active.';
                return event.returnValue;
            };
            const mountRefreshConfirmation = () => {
                if (refreshConfirmationMounted) return;
                window.addEventListener('beforeunload', refreshConfirmation);
                refreshConfirmationMounted = true;
            };
            const unmountRefreshConfirmation = () => {
                if (!refreshConfirmationMounted) return;
                window.removeEventListener('beforeunload', refreshConfirmation);
                refreshConfirmationMounted = false;
            };
            const stopSystemLoadMonitoring = () => {
                if (loadMonitorController) loadMonitorController.abort();
                loadMonitorController = null;
                loadMonitorTask = null;
            };
            const startSystemLoadMonitoring = jobId => {
                if (loadMonitorTask || !jobId) return;
                loadMonitorTask = (async () => {
                    while (!pageLeaving && activeJobId === jobId && !jobFinished) {
                        const controller = new AbortController();
                        loadMonitorController = controller;
                        try {
                            // This request remains open only while the browser is connected
                            // and Blender's current process is alive.
                            await fetch(`/Render/jobs/${jobId}/system-loads/record`, {
                                method: 'POST', cache: 'no-store', signal: controller.signal
                            });
                        } catch (error) {
                            if (error.name === 'AbortError') break;
                        } finally {
                            if (loadMonitorController === controller) loadMonitorController = null;
                        }
                        if (activeJobId === jobId && !jobFinished)
                            await new Promise(resolve => window.setTimeout(resolve, 1000));
                    }
                })().finally(() => { loadMonitorTask = null; });
            };
            const updateSystemLoadStatus = snapshot => {
                const cpuRaw = snapshot?.cpuLoad5LastSecsAvg ?? snapshot?.CpuLoad5LastSecsAvg;
                const gpuRaw = snapshot?.gpuLoad5LastSecsAvg ?? snapshot?.GpuLoad5LastSecsAvg;
                const vramRaw = snapshot?.vramUsedMb ?? snapshot?.VramUsedMb;
                const cpu = Number(cpuRaw);
                const gpu = gpuRaw == null ? null : Number(gpuRaw);
                const vram = vramRaw == null ? null : Number(vramRaw);
                const cpuText = Number.isFinite(cpu) ? `${cpu.toFixed(1)}%` : 'n/a';
                const gpuText = gpu !== null && Number.isFinite(gpu) ? `${gpu.toFixed(1)}%` : 'n/a';
                const vramText = vram !== null && Number.isFinite(vram) ? `${vram.toFixed(0)} MB` : 'n/a';
                systemLoadStatus.textContent = `CPU: ${cpuText}, GPU: ${gpuText}, VRAM: ${vramText}`;
            };
            window.addEventListener('pagehide', () => { pageLeaving = true; stopSystemLoadMonitoring(); });

            const value = id => document.getElementById(id).value;
            const number = id => Number.parseInt(value(id), 10);
            const enumKind = kind => {
                if (kind === 0 || kind === 'Runner') return 'runner';
                if (kind === 1 || kind === 'Blender') return 'blender';
                if (kind === 2 || kind === 'Gpu' || kind === 'GPU') return 'gpu';
                return 'blender';
            };
            const appendLine = (message, kind, timestamp) => {
                const line = document.createElement('span');
                const category = enumKind(kind);
                line.className = `render-page__log-line render-page__log-${category}` + (/\[(ERROR|FAIL|FATAL|CRASH)\]/i.test(message) ? ' render-page__log-error' : '');
                const time = timestamp ? new Date(timestamp).toLocaleTimeString() + ' ' : '';
                line.textContent = time + message;
                consoleElement.appendChild(line);
                while (consoleElement.childElementCount > 8000)
                    consoleElement.firstElementChild?.remove();
            };
            const resetConsole = () => {
                consoleElement.replaceChildren();
                lastLogKey = null;
            };
            const setRunning = running => {
                renderButton.disabled = running;
                if (!running) stopButton.hidden = true;
                consoleDot.classList.toggle('render-page__console-dot--live', running);
                consoleMode.textContent = running ? 'Rendering' : 'Idle';
            };
            const stopPolling = () => {
                if (pollHandle !== null) window.clearInterval(pollHandle);
                pollHandle = null;
            };

            // Refresh the three editable path menus from the JSON history returned
            // by the server after a render request has been accepted.
            const refreshHistoryMenus = history => {
                if (!Array.isArray(history)) return;
                const menus = [
                    ['blenderExecutableHistory', 'blenderExecutable', 'BlenderExecutable'],
                    ['sceneHistory', 'scene', 'Scene'],
                    ['outputPatternHistory', 'outputPattern', 'OutputPattern']
                ];
                for (const [menuId, camelName, pascalName] of menus) {
                    const menu = document.getElementById(menuId);
                    menu.replaceChildren();
                    for (const preset of history) {
                        const option = document.createElement('option');
                        option.value = preset[camelName] ?? preset[pascalName] ?? '';
                        if (option.value) menu.appendChild(option);
                    }
                }
            };

            const refreshSceneChoiceMenus = history => {
                if (!Array.isArray(history)) return;
                const scenePath = value('ScenePath');
                const current = history.find(x => (x.scene ?? x.Scene ?? '').toLowerCase() === scenePath.toLowerCase());
                if (!current) return;
                const menus = [
                    ['startFrameHistory', current.startFrames ?? current.StartFrames],
                    ['endFrameHistory', current.endFrames ?? current.EndFrames],
                    ['samplesHistory', current.samples ?? current.Samples]
                ];
                for (const [id, values] of menus) {
                    const menu = document.getElementById(id);
                    menu.replaceChildren();
                    for (const n of [...(values ?? [])].reverse()) {
                        const option = document.createElement('option');
                        option.value = n;
                        menu.appendChild(option);
                    }
                }
            };

            async function pollJob() {
                if (!activeJobId) return false;
                try {
                    const [logsResponse, jobResponse, loadsResponse] = await Promise.all([
                        fetch(`/Render/jobs/${activeJobId}/logs?take=8000`, { cache: 'no-store' }),
                        fetch(`/Render/jobs/${activeJobId}`, { cache: 'no-store' }),
                        fetch(`/Render/jobs/${activeJobId}/system-loads`, { cache: 'no-store' })
                    ]);
                    if (!logsResponse.ok || !jobResponse.ok) throw new Error('Unable to read render job status/logs.');
                    const logs = await logsResponse.json();
                    const job = await jobResponse.json();
                    if (loadsResponse.ok) updateSystemLoadStatus(await loadsResponse.json());
                    if (Array.isArray(logs) && logs.length) {
                        const keyOf = entry => `${entry.timestamp ?? entry.Timestamp}|${entry.message ?? entry.Message ?? ''}`;
                        const previousIndex = lastLogKey === null ? -1 : logs.findIndex(entry => keyOf(entry) === lastLogKey);
                        if (lastLogKey !== null && previousIndex < 0) resetConsole();
                        const startIndex = lastLogKey === null || previousIndex < 0 ? 0 : previousIndex + 1;
                        for (const entry of logs.slice(startIndex)) appendLine(entry.message ?? entry.Message ?? '', entry.kind ?? entry.Kind, entry.timestamp ?? entry.Timestamp);
                        lastLogKey = keyOf(logs[logs.length - 1]);
                    }
                    const status = job.status;
                    const statusText = ({0:'Queued',1:'Running',2:'Completed',3:'Failed',4:'Cancelled'})[status] ?? String(status);
                    jobStatus.textContent = `${statusText} · ${job.currentChunk ?? 0}/${job.totalChunks ?? 0} chunks`;
                    jobStatus.className = status === 1 || status === 0 ? 'render-page__job-status--running' : (status === 3 ? 'render-page__job-status--failed' : '');
                    if ([2,3,4,'Completed','Failed','Cancelled'].includes(status)) {
                        stopPolling();
                        stopSystemLoadMonitoring();
                        unmountRefreshConfirmation();
                        setRunning(false);
                        consoleMode.textContent = statusText;
                        appendLine(`[JOB] ${statusText}${job.error ? ': ' + job.error : '.'}`, status === 3 ? 'Runner' : 'Blender', new Date().toISOString());
                        jobFinished = true;
                        systemLoadStatus.textContent = 'CPU: --%, GPU: n/a, VRAM: n/a';
                        return false;
                    }
                    return true;
                } catch (error) {
                    appendLine(`[UI] ${error.message}`, 'Runner', new Date().toISOString());
                    return true;
                }
            }

            async function refreshRunningRenders() {
                try {
                    const response = await fetch('/Render/running', { cache: 'no-store' });
                    if (!response.ok) return;
                    const jobs = await response.json();
                    if (!activeJobId && jobs.length) {
                        const candidate = jobs.find(x => x.status === 1 || x.status === 0 || x.status === 'Running' || x.status === 'Queued');
                        if (candidate) {
                            activeJobId = candidate.id;
                            jobFinished = false;
                            setRunning(true);
                            stopButton.hidden = false;
                            mountRefreshConfirmation();
                            startSystemLoadMonitoring(activeJobId);
                            const stillRunning = await pollJob();
                            if (stillRunning && !jobFinished && pollHandle === null)
                                pollHandle = window.setInterval(pollJob, 1000);
                        }
                    }
                    runningCount.textContent = `(${jobs.length})`;
                    runningRenders.replaceChildren();
                    if (!jobs.length) {
                        runningRenders.className = 'render-page__empty-running';
                        runningRenders.textContent = 'No queued or running renders.';
                        return;
                    }
                    runningRenders.className = '';
                    for (const job of jobs) {
                        const item = document.createElement('div');
                        item.className = 'render-page__running-job';
                        const info = document.createElement('div');
                        info.className = 'render-page__running-job-info';
                        const title = document.createElement('div');
                        title.className = 'render-page__running-job-title';
                        const status = ({0:'Queued',1:'Running'})[job.status] ?? 'Active';
                        title.textContent = `${status} · ${String(job.id).slice(0, 8)} · frames ${job.parameters?.frameStart ?? '?'}–${job.parameters?.frameEnd ?? '?'}`;
                        const scene = document.createElement('div');
                        scene.className = 'render-page__running-job-scene';
                        scene.textContent = job.parameters?.scenePath ?? '';
                        info.append(title, scene);
                        const stop = document.createElement('button');
                        stop.type = 'button';
                        stop.className = 'render-page__job-stop';
                        stop.textContent = 'Stop';
                        stop.dataset.jobId = job.id;
                        item.append(info, stop);
                        runningRenders.appendChild(item);
                    }
                } catch { /* A temporary polling failure must not affect a render. */ }
            }

            async function stopJob(jobId) {
                if (!jobId) return;
                try {
                    const response = await fetch(`/Render/jobs/${jobId}/stop`, { method: 'POST' });
                    const result = await response.json().catch(() => ({}));
                    if (!response.ok) throw new Error(result.message || 'Unable to stop render.');
                    appendLine(`[UI] Stop requested for ${jobId}.`, 'Runner', new Date().toISOString());
                    await refreshRunningRenders();
                } catch (error) {
                    appendLine(`[STOP] ${error.message}`, 'Runner', new Date().toISOString());
                }
            }

            stopButton.addEventListener('click', () => stopJob(activeJobId));
            runningRenders.addEventListener('click', event => {
                const button = event.target.closest('button[data-job-id]');
                if (button) stopJob(button.dataset.jobId);
            });
            refreshRunningRenders();
            window.setInterval(refreshRunningRenders, 2000);

            form.addEventListener('submit', async event => {
                event.preventDefault();
                if (!form.reportValidity()) return;
                const frameStart = number('FrameStart');
                const frameEnd = number('FrameEnd');
                if (frameEnd < frameStart) {
                    alert('End Frame must be greater than or equal to Start Frame.');
                    return;
                }
                stopPolling();
                resetConsole();
                activeJobId = null;
                jobFinished = false;
                setRunning(true);
                jobStatus.textContent = 'Submitting render…';
                jobStatus.className = 'render-page__job-status--running';
                appendLine('[UI] Submitting render request…', 'Runner', new Date().toISOString());

                const request = {
                    blenderExe: value('BlenderExe'),
                    scenePath: value('ScenePath'),
                    outputPattern: value('OutputPattern'),
                    outputExtension: value('OutputExtension'),
                    framePadding: number('FramePadding'),
                    frameStart,
                    frameEnd,
                    chunkSize: number('ChunkSize'),
                    maxSamples: number('MaxSamples'),
                    renderEngine: value('RenderEngine'),
                    imageFormat: value('ImageFormat'),
                    maxRetries: number('MaxRetries'),
                    retryDelaySeconds: number('RetryDelaySeconds'),
                    gpuBackend: value('GpuBackend'),
                    overwrite: document.getElementById('Overwrite').checked
                };

                try {
                    const response = await fetch('/Render/start', {
                        method: 'POST',
                        headers: { 'Content-Type': 'application/json' },
                        body: JSON.stringify(request)
                    });
                    const result = await response.json();
                    if (!response.ok) throw new Error(result.title || result.message || JSON.stringify(result));
                    activeJobId = result.id ?? result.Id;
                    if (!activeJobId) throw new Error('Render was accepted, but no job ID was returned.');
                    refreshHistoryMenus(result.runHistory ?? result.RunHistory);
                    refreshSceneChoiceMenus(result.runHistory ?? result.RunHistory);
                    stopButton.hidden = false;
                    mountRefreshConfirmation();
                    startSystemLoadMonitoring(activeJobId);
                    refreshRunningRenders();
                    appendLine(`[JOB] Accepted: ${activeJobId}`, 'Runner', new Date().toISOString());
                    const stillRunning = await pollJob();
                    if (stillRunning && !jobFinished) pollHandle = window.setInterval(pollJob, 1000);
                } catch (error) {
                    appendLine(`[ERROR] ${error.message}`, 'Runner', new Date().toISOString());
                    jobStatus.textContent = 'Submission failed';
                    jobStatus.className = 'render-page__job-status--failed';
                    stopSystemLoadMonitoring();
                    unmountRefreshConfirmation();
                    setRunning(false);
                }
            });
        })();



(() => {
    const button = document.getElementById('checkBlenderButton');
    if (!button) return;
    const pathInput = document.getElementById('blenderExecutablePath');
    const status = document.getElementById('blenderCheckStatus');
    button.addEventListener('click', async () => {
        const path = pathInput.value.trim();
        button.disabled = true;
        status.className = 'welcome-page__check-status';
        status.textContent = 'Checking Blender executable…';
        try {
            const response = await fetch('/Welcome/check-blender', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ path }) });
            const result = await response.json();
            status.textContent = result.message || (result.available ? 'Blender is available.' : 'Blender is not available.');
            status.className = 'welcome-page__check-status ' + (result.available ? 'welcome-page__check-status--success' : 'welcome-page__check-status--error');
            if (result.available) pathInput.value = result.path;
        } catch (error) {
            status.textContent = `Check failed: ${error.message}`;
            status.className = 'welcome-page__check-status welcome-page__check-status--error';
        } finally { button.disabled = false; }
    });
})();
