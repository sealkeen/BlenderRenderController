import { ChangeDetectorRef, Component, ElementRef, OnDestroy, OnInit, ViewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import {
    RenderConfiguration,
    RenderJob,
    RenderLogEntry,
    RenderOptions,
    RenderRunPreset,
    SystemLoadSnapshot
} from '../models/render.models';
import { RenderService } from '../services/render.service';
import { BlendExplorerComponent } from '../explorers/blend-explorer.component';
import { BlendExplorerImportResult } from '../models/render.models';

interface ConsoleLine {
    text: string;
    cssClass: string;
}

@Component({
    selector: 'app-render',
    standalone: true,
    imports: [FormsModule, RouterLink, BlendExplorerComponent],
    templateUrl: './render.html'
})
export class Render implements OnInit, OnDestroy {
    options: RenderOptions = this.defaultOptions();
    history: RenderRunPreset[] = [];
    runningJobs: RenderJob[] = [];
    consoleLines: ConsoleLine[] = [
        { text: 'Blender Render Controller', cssClass: 'render-page__log-runner' },
        { text: 'Ready. Configure the render properties, then press Render.', cssClass: '' },
        { text: 'The console displays runner, Blender and GPU recovery messages.', cssClass: '' }
    ];

    jobStatus = 'No active job';
    consoleMode = 'Idle';
    systemLoadStatus = 'CPU: --%, GPU: n/a, VRAM: n/a';
    activeJobId: string | null = null;
    submitting = false;
    loading = true;
    private pollTimer: ReturnType<typeof setInterval> | null = null;
    private runningTimer: ReturnType<typeof setInterval> | null = null;
    private loadAbort: AbortController | null = null;
    private lastLogKey: string | null = null;
    private jobFinished = true;
    private pageLeaving = false;
    private readonly beforeUnloadHandler = (event: BeforeUnloadEvent) => {
        if (!this.activeJobId || this.jobFinished) return;
        event.preventDefault();
        event.returnValue = 'A Blender render is still active.';
    };

    @ViewChild('renderForm') renderForm?: ElementRef<HTMLFormElement>;

    constructor(
        private readonly api: RenderService,
        private readonly changeDetector: ChangeDetectorRef
    ) {}

    ngOnInit(): void {
        window.addEventListener('beforeunload', this.beforeUnloadHandler);
        this.loadConfiguration();
        this.runningTimer = setInterval(() => void this.refreshRunningRenders(), 2000);
    }

    ngOnDestroy(): void {
        this.pageLeaving = true;
        window.removeEventListener('beforeunload', this.beforeUnloadHandler);
        this.stopPolling();
        this.stopSystemLoadMonitoring();
        if (this.runningTimer) clearInterval(this.runningTimer);
    }

    private defaultOptions(): RenderOptions {
        return {
            blenderExe: '',
            scenePath: '',
            outputPattern: '',
            outputExtension: '.png',
            framePadding: 4,
            frameStart: 1,
            frameEnd: 1,
            chunkSize: 64,
            maxSamples: 256,
            renderEngine: 'BLENDER_EEVEE',
            imageFormat: 'PNG',
            maxRetries: 3,
            retryDelaySeconds: 10,
            gpuBackend: 'vulkan',
            overwrite: false
        };
    }

    private async loadConfiguration(): Promise<void> {
        try {
            const data = await firstValueFrom(this.api.getConfiguration());
            this.applyConfiguration(data);
            await this.refreshRunningRenders();
        } catch (error) {
            this.appendLine(`[ERROR] Unable to load render configuration: ${this.errorMessage(error)}`, 'Runner');
        } finally {
            this.loading = false;
            this.changeDetector.detectChanges();
        }
    }

    private applyConfiguration(data: RenderConfiguration): void {
        this.options = { ...this.options, ...data.options };
        this.history = data.runHistory ?? [];
        this.runningJobs = data.runningJobs ?? [];
    }

    get blenderExecutableHistory(): string[] {
        return [...new Set(this.history.map(x => x.blenderExecutable).filter(Boolean))];
    }

    get sceneHistory(): string[] {
        return [...new Set(this.history.map(x => x.scene).filter(Boolean))];
    }

    get outputPatternHistory(): string[] {
        return [...new Set(this.history.map(x => x.outputPattern).filter(Boolean))];
    }

    get currentScenePreset(): RenderRunPreset | undefined {
        return this.history.find(x => x.scene.toLowerCase() === this.options.scenePath.toLowerCase());
    }

    get startFrameHistory(): number[] {
        return [...(this.currentScenePreset?.startFrames ?? [])].reverse();
    }

    get endFrameHistory(): number[] {
        return [...(this.currentScenePreset?.endFrames ?? [])].reverse();
    }

    get samplesHistory(): number[] {
        return [...(this.currentScenePreset?.samples ?? [])].reverse();
    }

    onBlendSceneSelected(path: string): void {
        this.options.scenePath = path;
        this.onSceneChanged();
        this.changeDetector.detectChanges();
    }

    onSceneChanged(): void {
        const preset = this.currentScenePreset;
        if (!preset) return;
        if (preset.startFrames.length) this.options.frameStart = preset.startFrames[preset.startFrames.length - 1];
        if (preset.endFrames.length) this.options.frameEnd = preset.endFrames[preset.endFrames.length - 1];
        if (preset.samples.length) this.options.maxSamples = preset.samples[preset.samples.length - 1];
    }

    async submitRender(): Promise<void> {
        if (this.submitting || this.activeJobId) return;
        if (this.renderForm && !this.renderForm.nativeElement.reportValidity()) return;
        if (!this.options.blenderExe.trim() || !this.options.scenePath.trim() || !this.options.outputPattern.trim()) {
            this.appendLine('[ERROR] Blender executable, scene and output pattern are required.', 'Runner');
            return;
        }
        if (this.options.frameEnd < this.options.frameStart) {
            this.appendLine('[ERROR] End Frame must be greater than or equal to Start Frame.', 'Runner');
            return;
        }

        this.stopPolling();
        this.consoleLines = [];
        this.lastLogKey = null;
        this.jobFinished = false;
        this.submitting = true;
        this.jobStatus = 'Submitting render…';
        this.consoleMode = 'Rendering';
        this.appendLine('[UI] Submitting render request…', 'Runner');
        this.changeDetector.detectChanges();

        try {
            const result = await firstValueFrom(this.api.start(this.options));
            this.activeJobId = result.id;
            if (!this.activeJobId) throw new Error('Render was accepted, but no job ID was returned.');
            this.history = result.runHistory ?? this.history;
            this.appendLine(`[JOB] Accepted: ${this.activeJobId}`, 'Runner');
            this.startSystemLoadMonitoring(this.activeJobId);
            await this.pollJob();
            if (this.activeJobId && !this.jobFinished)
                this.pollTimer = setInterval(() => void this.pollJob(), 1000);
            void this.refreshRunningRenders();
        } catch (error) {
            this.appendLine(`[ERROR] ${this.errorMessage(error)}`, 'Runner');
            this.jobStatus = 'Submission failed';
            this.consoleMode = 'Failed';
            this.jobFinished = true;
            this.stopSystemLoadMonitoring();
        } finally {
            this.submitting = false;
            this.changeDetector.detectChanges();
        }
    }

    private async attachToJob(jobId: string): Promise<void> {
        if (this.activeJobId) return;
        this.activeJobId = jobId;
        this.jobFinished = false;
        this.startSystemLoadMonitoring(jobId);
        await this.pollJob();
        if (this.activeJobId && !this.jobFinished && !this.pollTimer)
            this.pollTimer = setInterval(() => void this.pollJob(), 1000);
        this.changeDetector.detectChanges();
    }

    private async pollJob(): Promise<boolean> {
        const id = this.activeJobId;
        if (!id) return false;
        try {
            const [logs, job, loads] = await Promise.all([
                firstValueFrom(this.api.getLogs(id)),
                firstValueFrom(this.api.getJob(id)),
                firstValueFrom(this.api.getSystemLoads(id)).catch(() => null)
            ]);
            if (loads) this.updateSystemLoadStatus(loads);
            this.appendNewLogs(logs);
            const status = job.status;
            const statusText = this.statusText(status);
            this.jobStatus = `${statusText} · ${job.currentChunk ?? 0}/${job.totalChunks ?? 0} chunks`;
            if (this.isTerminal(status)) {
                this.stopPolling();
                this.stopSystemLoadMonitoring();
                this.jobFinished = true;
                this.consoleMode = statusText;
                this.appendLine(`[JOB] ${statusText}${job.error ? ': ' + job.error : '.'}`, status === 3 ? 'Runner' : 'Blender');
                this.systemLoadStatus = 'CPU: --%, GPU: n/a, VRAM: n/a';
                this.activeJobId = null;
                void this.refreshRunningRenders();
                this.changeDetector.detectChanges();
                return false;
            }
            this.consoleMode = statusText;
            this.changeDetector.detectChanges();
            return true;
        } catch (error) {
            this.appendLine(`[UI] ${this.errorMessage(error)}`, 'Runner');
            this.changeDetector.detectChanges();
            return true;
        }
    }

    private appendNewLogs(logs: RenderLogEntry[]): void {
        if (!Array.isArray(logs) || !logs.length) return;
        const keyOf = (entry: RenderLogEntry) => `${entry.timestamp}|${entry.message ?? ''}`;
        const previousIndex = this.lastLogKey === null ? -1 : logs.findIndex(entry => keyOf(entry) === this.lastLogKey);
        if (this.lastLogKey !== null && previousIndex < 0) {
            this.consoleLines = [];
            this.lastLogKey = null;
        }
        const start = this.lastLogKey === null ? 0 : previousIndex + 1;
        for (const entry of logs.slice(start))
            this.appendLine(entry.message ?? '', entry.kind);
        this.lastLogKey = keyOf(logs[logs.length - 1]);
    }

    private async refreshRunningRenders(): Promise<void> {
        try {
            const jobs = await firstValueFrom(this.api.getRunning());
            this.runningJobs = jobs ?? [];
            if (!this.activeJobId) {
                const candidate = this.runningJobs.find(job => this.isActive(job.status));
                if (candidate) await this.attachToJob(candidate.id);
            }
        } catch {
            // A transient monitoring failure must not affect a running Blender job.
        } finally {
            this.changeDetector.detectChanges();
        }
    }

    async stopJob(jobId: string | null): Promise<void> {
        if (!jobId) return;
        try {
            await firstValueFrom(this.api.stop(jobId));
            this.appendLine(`[UI] Stop requested for ${jobId}.`, 'Runner');
            await this.refreshRunningRenders();
        } catch (error) {
            this.appendLine(`[STOP] ${this.errorMessage(error)}`, 'Runner');
        }
    }

    private startSystemLoadMonitoring(jobId: string): void {
        if (this.loadAbort) return;
        const controller = new AbortController();
        this.loadAbort = controller;
        void (async () => {
            while (!this.pageLeaving && this.activeJobId === jobId && !this.jobFinished && !controller.signal.aborted) {
                try {
                    await fetch(`/Render/jobs/${jobId}/system-loads/record`, {
                        method: 'POST',
                        cache: 'no-store',
                        signal: controller.signal
                    });
                } catch (error) {
                    if ((error as Error).name === 'AbortError') break;
                }
                if (this.activeJobId === jobId && !this.jobFinished && !controller.signal.aborted)
                    await new Promise(resolve => setTimeout(resolve, 1000));
            }
        })().finally(() => {
            if (this.loadAbort === controller) this.loadAbort = null;
        });
    }

    private stopSystemLoadMonitoring(): void {
        this.loadAbort?.abort();
        this.loadAbort = null;
    }

    private updateSystemLoadStatus(snapshot: SystemLoadSnapshot): void {
        const cpu = snapshot.cpuLoad5LastSecsAvg;
        const gpu = snapshot.gpuLoad5LastSecsAvg;
        const vram = snapshot.vramUsedMb;
        this.systemLoadStatus = `CPU: ${cpu == null ? 'n/a' : `${cpu.toFixed(1)}%`}, GPU: ${gpu == null ? 'n/a' : `${gpu.toFixed(1)}%`}, VRAM: ${vram == null ? 'n/a' : `${vram.toFixed(0)} MB`}`;
    }

    private appendLine(message: string, kind: number | string): void {
        const category = kind === 0 || kind === 'Runner' ? 'runner' :
            kind === 2 || kind === 'Gpu' || kind === 'GPU' ? 'gpu' : 'blender';
        const isError = /\[(ERROR|FAIL|FATAL|CRASH)\]/i.test(message);
        this.consoleLines.push({
            text: `${new Date().toLocaleTimeString()} ${message}`,
            cssClass: `render-page__log-${category}${isError ? ' render-page__log-error' : ''}`
        });
        if (this.consoleLines.length > 8000)
            this.consoleLines.splice(0, this.consoleLines.length - 8000);
    }

    private stopPolling(): void {
        if (this.pollTimer) clearInterval(this.pollTimer);
        this.pollTimer = null;
    }

    private isTerminal(status: number | string): boolean {
        return status === 2 || status === 3 || status === 4 ||
            status === 'Completed' || status === 'Failed' || status === 'Cancelled';
    }

    private isActive(status: number | string): boolean {
        return status === 0 || status === 1 || status === 'Queued' || status === 'Running';
    }

    statusText(status: number | string): string {
        return ({ 0: 'Queued', 1: 'Running', 2: 'Completed', 3: 'Failed', 4: 'Cancelled' } as Record<number, string>)[Number(status)] ?? String(status);
    }

    jobFrameRange(job: RenderJob): string {
        return `${job.parameters?.frameStart ?? '?'}–${job.parameters?.frameEnd ?? '?'}`;
    }

    private errorMessage(error: unknown): string {
        const value = error as { error?: { title?: string; message?: string }; message?: string };
        return value?.error?.title ?? value?.error?.message ?? value?.message ?? 'Unexpected request failure.';
    }
}
