import { ChangeDetectorRef, Component, EventEmitter, Input, OnDestroy, Output } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import {
    BlendExplorerEntry,
    BlendExplorerImportResult,
    BlendExplorerListing
} from '../models/render.models';
import { BlendExplorerService } from '../services/blend-explorer.service';
import { ExplorerState, getExplorerErrorMessage, useExplorer } from './use-explorer';

@Component({
    selector: 'app-blend-explorer',
    standalone: true,
    templateUrl: './blend-explorer.component.html'
})
export class BlendExplorerComponent implements OnDestroy {
    @Input() selectionOnly = false;
    @Output() readonly pathSelected = new EventEmitter<string>();
    @Output() readonly importCompleted = new EventEmitter<BlendExplorerImportResult>();

    readonly explorer: ExplorerState<BlendExplorerListing>;
    importing = false;

    private readonly beforeUnloadHandler = (event: BeforeUnloadEvent) => {
        if (!this.importing) return;
        event.preventDefault();
        event.returnValue = 'Blender is reading the selected project. Leaving now may interrupt the operation.';
    };

    constructor(
        private readonly api: BlendExplorerService,
        private readonly changeDetector: ChangeDetectorRef
    ) {
        this.explorer = useExplorer<BlendExplorerListing>({
            getRoots: () => this.api.getRoots(),
            browse: path => this.api.browse(path),
            describe: listing =>
                `${listing.directories.length} folders · ${listing.blendFiles.length} blend files`
        });
    }

    async openExplorer(): Promise<void> {
        await this.explorer.open();
        this.changeDetector.detectChanges();
    }

    closeExplorer(): void {
        if (!this.importing) {
            this.explorer.close();
            this.changeDetector.detectChanges();
        }
    }

    browse(path: string): void {
        void this.explorer.browse(path).finally(() => this.changeDetector.detectChanges());
    }

    selectBlendFile(file: BlendExplorerEntry): void {
        this.explorer.selectPath(file.path, file.name);
        this.changeDetector.detectChanges();
    }

    async goUp(): Promise<void> {
        await this.explorer.goUp();
        this.changeDetector.detectChanges();
    }

    chooseSelectedPath(): void {
        if (!this.explorer.selectedPath) return;
        this.pathSelected.emit(this.explorer.selectedPath);
        this.explorer.close();
        this.changeDetector.detectChanges();
    }

    async importSelected(): Promise<void> {
        const path = this.explorer.selectedPath;
        if (!path || this.importing)
            return;

        this.importing = true;
        window.addEventListener('beforeunload', this.beforeUnloadHandler);
        this.explorer.status = 'Blender is loading the .blend file and reading the active scene output path. Please wait…';

        try {
            const result = await firstValueFrom(this.api.importProject(path));
            this.explorer.status =
                `Loaded ${result.importedCount} render result(s) from ${result.outputDirectory}`;
            this.explorer.close();
            this.importCompleted.emit(result);
        } catch (error) {
            this.explorer.status = getExplorerErrorMessage(error);
        } finally {
            this.importing = false;
            window.removeEventListener('beforeunload', this.beforeUnloadHandler);
            this.changeDetector.detectChanges();
        }
    }

    ngOnDestroy(): void {
        window.removeEventListener('beforeunload', this.beforeUnloadHandler);
    }

}
