import { ChangeDetectorRef, Component, OnDestroy, OnInit } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { firstValueFrom, Subscription } from 'rxjs';
import { BlendExplorerImportResult, RenderFolderEntry, RenderResultsData } from '../models/render.models';
import { RenderService } from '../services/render.service';
import { BlendExplorerComponent } from '../explorers/blend-explorer.component';
import { FolderExplorerComponent } from '../explorers/folder-explorer.component';

@Component({
    selector: 'app-render-results',
    standalone: true,
    imports: [RouterLink, BlendExplorerComponent, FolderExplorerComponent],
    templateUrl: './render-results.html'
})
export class RenderResults implements OnInit, OnDestroy {
    data: RenderResultsData = {
        scenes: [], selectedScene: null, selectedResult: null,
        pagedResults: [], page: 1, pageSize: 25, totalPages: 1, totalResults: 0
    };
    loading = true;
    errorMessage = '';
    
    scenes: { scene: string; renderResults: string[] }[] = [];
    folderImportStatus = '';
    folders: RenderFolderEntry[] = [];
    viewSource: 'scene' | 'folder' = 'scene';
    selectedFolder: string | null = null;

    private routeSubscription?: Subscription;
    private resultsRequestId = 0;
    
    constructor(
        private readonly route: ActivatedRoute,
        private readonly router: Router,
        private readonly api: RenderService,
        private readonly changeDetector: ChangeDetectorRef
    ) {}

    ngOnInit(): void {
        void this.loadFolders();
        this.routeSubscription = this.route.queryParamMap.subscribe(params => {
            void this.loadResults({
                scene: params.get('scene'),
                result: params.get('result'),
                source: params.get('source') === 'folder' ? 'folder' : 'scene',
                folder: params.get('folder'),
                page: params.has('page') ? (Number(params.get('page')) || 1) : undefined,
                pageSize: Number(params.get('pageSize')) || 25
            });
        });
    }

    ngOnDestroy(): void {
        this.routeSubscription?.unsubscribe();
    }

    private async loadResults(params: {
        scene: string | null;
        result: string | null;
        page?: number;
        pageSize: number;
        source?: 'scene' | 'folder';
        folder?: string | null;
    }): Promise<void> {
        const requestId = ++this.resultsRequestId;
        this.loading = true;
        this.errorMessage = '';

        this.loading = true;
        this.errorMessage = '';

        try {
            const data = await firstValueFrom(this.api.getResults(params));

            if (requestId !== this.resultsRequestId)
                return;

            this.data = data;

            if (data.scenes.length > 0)
                this.scenes = data.scenes;

            this.data = data;

            this.viewSource = params.source ?? 'scene';
            this.selectedFolder = this.viewSource === 'folder'
                ? data.selectedFolder ?? params.folder ?? null
                : null;
        } catch (error) {
            if (requestId !== this.resultsRequestId)
                return;

            this.errorMessage = this.errorText(error);
        } finally {
            if (requestId === this.resultsRequestId) {
                this.loading = false;
                this.changeDetector.detectChanges();
            }
        }
    }

    async loadFolders(): Promise<void> {
        try {
            this.folders = await firstValueFrom(this.api.getRenderFolders());
            this.changeDetector.detectChanges();
        } catch (error) {
            this.folderImportStatus = this.errorText(error);
        }
    }

    selectFolder(folder: string): void {
        if (!folder) return;

        this.viewSource = 'folder';
        this.selectedFolder = folder;

        void this.router.navigate(['/RenderResults'], {
            queryParams: {
                source: 'folder',
                folder,
                scene: null,
                result: null,
                page: 1,
                pageSize: this.data.pageSize
            }
        });
    }

    selectScene(scene: string): void {
        if (!scene) return;

        this.viewSource = 'scene';
        this.selectedFolder = null;

        void this.router.navigate(['/RenderResults'], {
            queryParams: {
                source: 'scene',
                scene,
                folder: null,
                result: null,
                page: 1,
                pageSize: this.data.pageSize
            }
        });
    }

    selectResult(path: string): void {
        void this.router.navigate(['/RenderResults'], {
            queryParams: {
                source: this.viewSource,
                folder: this.viewSource === 'folder' ? this.selectedFolder : null,
                scene: this.viewSource === 'scene' ? this.data.selectedScene : null,
                result: path,
                page: this.data.page,
                pageSize: this.data.pageSize
            }
        });
    }

    setPageSize(value: string): void {
        const pageSize = Number(value) || 25;
        void this.router.navigate(['/RenderResults'], {
            queryParams: {
                source: this.viewSource,
                folder: this.selectedFolder,
                scene: this.data.selectedScene,
                result: this.data.selectedResult,
                page: this.data.page,
                pageSize
            }
        });
    }

    goToPage(page: number): void {
        void this.router.navigate(['/RenderResults'], {
            queryParams: {
                source: this.viewSource,
                folder: this.viewSource === 'folder' ? this.selectedFolder : null,
                scene: this.viewSource === 'scene' ? this.data.selectedScene : null,
                result: this.data.selectedResult,
                page,
                pageSize: this.data.pageSize
            }
        });
    }

    get mediaUrl(): string | null {
        if (!this.data.selectedResult) return null;

        if (this.viewSource === 'folder')
            return this.selectedFolder
                ? this.api.getFolderMediaUrl(this.selectedFolder, this.data.selectedResult)
                : null;

        return this.data.selectedScene
            ? this.api.getSceneMediaUrl(this.data.selectedScene, this.data.selectedResult)
            : null;
    }

    isVideo(path: string | null): boolean {
        const extension = this.extension(path);
        return ['.mp4', '.webm', '.mov', '.m4v'].includes(extension);
    }

    fileName(path: string): string {
        return path.split(/[\\/]/).pop() || path;
    }

    private extension(path: string | null): string {
        const name = path?.split(/[\\/]/).pop() ?? '';
        const index = name.lastIndexOf('.');
        return index >= 0 ? name.substring(index).toLowerCase() : '';
    }

    get pageStart(): number {
        return this.data.totalResults === 0 ? 0 : (this.data.page - 1) * this.data.pageSize + 1;
    }

    get pageEnd(): number {
        return Math.min(this.data.page * this.data.pageSize, this.data.totalResults);
    }

    getMediaUrlForSelectedScene(path: string): string {
        if (this.viewSource === 'folder')
            return this.selectedFolder ? this.api.getFolderMediaUrl(this.selectedFolder, path) : '';

        return this.data.selectedScene ? this.api.getSceneMediaUrl(this.data.selectedScene, path) : '';
    }

    onBlendImported(result: BlendExplorerImportResult): void {
        void this.router.navigate(['/RenderResults'], {
            queryParams: { scene: result.scene, page: 1, pageSize: this.data.pageSize }
        });
    }

    onFolderImported(result: BlendExplorerImportResult): void {
        this.folderImportStatus =
            `Imported ${result.importedCount} render result(s) from ${result.outputDirectory}.`;
        void this.loadFolders().then(() => this.selectFolder(result.outputDirectory));
    }

    private errorText(error: unknown): string {
        const value = error as { error?: { message?: string; title?: string }; message?: string };
        return value?.error?.message ?? value?.error?.title ?? value?.message ?? 'Request failed.';
    }
}
