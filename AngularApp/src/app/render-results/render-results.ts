import { ChangeDetectorRef, Component, OnDestroy, OnInit } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { firstValueFrom, Subscription } from 'rxjs';
import {
    BlendExplorerEntry,
    BlendExplorerImportResult,
    BlendExplorerListing,
    BlendExplorerRoot,
    FolderExplorerListing,
    RenderResultsData
} from '../models/render.models';
import { RenderService } from '../services/render.service';
import { BlendExplorerService } from '../services/blend-explorer.service';

@Component({
    selector: 'app-render-results',
    standalone: true,
    imports: [RouterLink],
    templateUrl: './render-results.html'
})
export class RenderResults implements OnInit, OnDestroy {
    data: RenderResultsData = {
        scenes: [], selectedScene: null, selectedResult: null,
        pagedResults: [], page: 1, pageSize: 25, totalPages: 1, totalResults: 0
    };
    loading = true;
    errorMessage = '';

    folderPickerOpen = false;
    folderListing: FolderExplorerListing | null = null;
    selectedFolder: string | null = null;
    folderExplorerStatus = 'Select a render output folder.';
    folderImporting = false;

    explorerOpen = false;
    roots: BlendExplorerRoot[] = [];
    listing: BlendExplorerListing | null = null;
    selectedBlendFile: string | null = null;
    explorerStatus = 'Select a .blend project.';
    importing = false;

    private routeSubscription?: Subscription;
    private readonly beforeUnloadHandler = (event: BeforeUnloadEvent) => {
        if (!this.importing) return;
        event.preventDefault();
        event.returnValue = 'Blender is reading the selected project. Leaving now may interrupt the operation.';
    };

    constructor(
        private readonly route: ActivatedRoute,
        private readonly router: Router,
        private readonly api: RenderService,
        private readonly explorer: BlendExplorerService,
        private readonly changeDetector: ChangeDetectorRef
    ) {}

    ngOnInit(): void {
        this.routeSubscription = this.route.queryParamMap.subscribe(params => {
            void this.loadResults({
                scene: params.get('scene'),
                result: params.get('result'),
                page: params.has('page') ? (Number(params.get('page')) || 1) : undefined,
                pageSize: Number(params.get('pageSize')) || 25
            });
        });
    }

    ngOnDestroy(): void {
        this.routeSubscription?.unsubscribe();
        window.removeEventListener('beforeunload', this.beforeUnloadHandler);
    }

    private async loadResults(params: {
        scene: string | null;
        result: string | null;
        page?: number;
        pageSize: number;
    }): Promise<void> {
        this.loading = true;
        this.errorMessage = '';
        try {
            this.data = await firstValueFrom(this.api.getResults(params));
        } catch (error) {
            this.errorMessage = this.errorText(error);
        } finally {
            this.loading = false;
            this.changeDetector.detectChanges();
        }
    }

    selectScene(scene: string): void {
        void this.router.navigate(['/RenderResults'], {
            queryParams: { scene, page: 1, pageSize: this.data.pageSize }
        });
    }

    selectResult(path: string): void {
        void this.router.navigate(['/RenderResults'], {
            queryParams: {
                scene: this.data.selectedScene,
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
                scene: this.data.selectedScene,
                result: this.data.selectedResult,
                page,
                pageSize: this.data.pageSize
            }
        });
    }

    get mediaUrl(): string | null {
        return this.data.selectedResult && this.data.selectedScene
            ? this.getMediaUrl(this.data.selectedScene, this.data.selectedResult)
            : null;
    }

    getMediaUrl(scene: string, path: string): string {
        return `/RenderResults/media?scene=${encodeURIComponent(scene)}&path=${encodeURIComponent(path)}`;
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

    async openExplorer(): Promise<void> {
        this.explorerOpen = true;
        this.roots = [];
        this.listing = null;
        this.selectedBlendFile = null;
        this.explorerStatus = 'Loading available locations…';
        try {
            this.roots = await firstValueFrom(this.explorer.getRoots());
            if (this.roots.length) await this.browse(this.roots[0].path);
            else this.explorerStatus = 'No browsable locations were found.';
        } catch (error) {
            this.explorerStatus = this.errorText(error);
        }
    }

    closeExplorer(): void {
        if (this.importing) return;
        this.explorerOpen = false;
    }

    async browse(path: string): Promise<void> {
        this.explorerStatus = 'Reading directory…';
        this.selectedBlendFile = null;
        try {
            this.listing = await firstValueFrom(this.explorer.browse(path));
            this.explorerStatus = `${this.listing.directories.length} folders · ${this.listing.blendFiles.length} blend files`;
        } catch (error) {
            this.explorerStatus = this.errorText(error);
        }
        this.changeDetector.detectChanges();
    }

    selectBlendFile(file: BlendExplorerEntry): void {
        this.selectedBlendFile = file.path;
        this.explorerStatus = `Selected: ${file.name}`;
    }

    goUp(): void {
        const parent = this.listing?.parentPath;
        if (parent) void this.browse(parent);
    }

    getMediaUrlForSelectedScene(path: string): string {
        return this.data.selectedScene ? this.getMediaUrl(this.data.selectedScene, path) : '';
    }

    async importSelected(): Promise<void> {
        if (!this.selectedBlendFile || this.importing) return;
        this.importing = true;
        window.addEventListener('beforeunload', this.beforeUnloadHandler);
        this.explorerStatus = 'Blender is loading the .blend file and reading the active scene output path. Please wait…';
        try {
            const result: BlendExplorerImportResult = await firstValueFrom(this.explorer.importProject(this.selectedBlendFile));
            this.explorerStatus = `Loaded ${result.importedCount} render result(s) from ${result.outputDirectory}`;
            this.explorerOpen = false;
            await this.router.navigate(['/RenderResults'], {
                queryParams: { scene: result.scene, page: 1, pageSize: this.data.pageSize }
            });
        } catch (error) {
            this.explorerStatus = this.errorText(error);
        } finally {
            this.importing = false;
            window.removeEventListener('beforeunload', this.beforeUnloadHandler);
            this.changeDetector.detectChanges();
        }
    }

    private errorText(error: unknown): string {
        const value = error as { error?: { message?: string; title?: string }; message?: string };
        return value?.error?.message ?? value?.error?.title ?? value?.message ?? 'Request failed.';
    }

    async openFolderPicker(): Promise<void> {
        this.folderPickerOpen = true;
        this.folderListing = null;
        this.selectedFolder = null;
        this.folderExplorerStatus = 'Loading available locations…';

        try {
            this.roots = await firstValueFrom(this.explorer.getRoots());

            if (this.roots.length > 0) {
                await this.browseFolder(this.roots[0].path);
            } else {
                this.folderExplorerStatus = 'No browsable locations were found.';
            }
        } catch (error) {
            this.folderExplorerStatus = this.errorText(error);
        }

        this.changeDetector.detectChanges();
    }

    closeFolderPicker(): void {
        if (this.folderImporting)
            return;

        this.folderPickerOpen = false;
    }

    async browseFolder(path: string): Promise<void> {
        this.folderExplorerStatus = 'Reading directory…';
        this.selectedFolder = null;

        try {
            this.folderListing = await firstValueFrom(
                this.explorer.browseFolder(path)
            );

            this.folderExplorerStatus =
                `${this.folderListing.directories.length} subfolders`;
        } catch (error) {
            this.folderExplorerStatus = this.errorText(error);
        }

        this.changeDetector.detectChanges();
    }

    selectFolder(folder: BlendExplorerEntry): void {
        this.selectedFolder = folder.path;
        this.folderExplorerStatus = `Selected: ${folder.name}`;
    }

    goUpFolder(): void {
        const parent = this.folderListing?.parentPath;

        if (parent)
            void this.browseFolder(parent);
    }

    async importSelectedFolder(): Promise<void> {
        if (!this.selectedFolder || this.folderImporting)
            return;

        this.folderImporting = true;
        this.folderExplorerStatus = 'Importing render output files…';

        try {
            const result: BlendExplorerImportResult = await firstValueFrom(
                this.explorer.importFolder(this.selectedFolder)
            );

            this.folderExplorerStatus =
                `Imported ${result.importedCount} render result(s) from ${result.outputDirectory}`;

            this.selectedFolder = result.outputDirectory;
            this.folderPickerOpen = false;
        } catch (error) {
            this.folderExplorerStatus = this.errorText(error);
        } finally {
            this.folderImporting = false;
            this.changeDetector.detectChanges();
        }
    }
}
