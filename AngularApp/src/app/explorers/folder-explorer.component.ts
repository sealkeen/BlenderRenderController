import { ChangeDetectorRef, Component, EventEmitter, Output } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import {
    BlendExplorerImportResult,
    FolderExplorerListing
} from '../models/render.models';
import { BlendExplorerService } from '../services/blend-explorer.service';
import { ExplorerState, getExplorerErrorMessage, useExplorer } from './use-explorer';

@Component({
    selector: 'app-folder-explorer',
    standalone: true,
    templateUrl: './folder-explorer.component.html'
})
export class FolderExplorerComponent {
    @Output() readonly importCompleted = new EventEmitter<BlendExplorerImportResult>();

    readonly explorer: ExplorerState<FolderExplorerListing>;
    importing = false;

    constructor(
        private readonly api: BlendExplorerService,
        private readonly changeDetector: ChangeDetectorRef
    ) {
        this.explorer = useExplorer<FolderExplorerListing>({
            getRoots: () => this.api.getRoots(),
            browse: path => this.api.browseFolder(path),
            describe: listing => `${listing.directories.length} subfolders`,
            selectCurrentPath: true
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

    async goUp(): Promise<void> {
        await this.explorer.goUp();
        this.changeDetector.detectChanges();
    }

    async importSelectedFolder(): Promise<void> {
        const path = this.explorer.selectedPath;
        if (!path || this.importing)
            return;

        this.importing = true;
        this.explorer.status = 'Importing supported render output files…';

        try {
            const result = await firstValueFrom(this.api.importFolder(path));
            this.explorer.status =
                `Imported ${result.importedCount} render result(s) from ${result.outputDirectory}`;
            this.explorer.close();
            this.importCompleted.emit(result);
        } catch (error) {
            this.explorer.status = getExplorerErrorMessage(error);
        } finally {
            this.importing = false;
            this.changeDetector.detectChanges();
        }
    }

}
