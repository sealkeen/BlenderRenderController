    import { Observable, firstValueFrom } from 'rxjs';
    import { BlendExplorerRoot, BlendExplorerEntry } from '../models/render.models';

    export interface ExplorerListingBase {
        currentPath: string;
        parentPath: string | null;
        directories: BlendExplorerEntry[];
    }

    export interface ExplorerOptions<TListing extends ExplorerListingBase> {
        getRoots: () => Observable<BlendExplorerRoot[]>;
        browse: (path: string) => Observable<TListing>;
        describe: (listing: TListing) => string;
        selectCurrentPath?: boolean;
    }

    /**
     * Shared state and operations for the Blend and Folder explorers.
     * Each component supplies its own browse endpoint and listing summary.
     */
    export class ExplorerState<TListing extends ExplorerListingBase> {
        roots: BlendExplorerRoot[] = [];
        listing: TListing | null = null;
        selectedPath: string | null = null;
        status = 'Choose a location.';
        isOpen = false;
        loading = false;

        constructor(private readonly options: ExplorerOptions<TListing>) {}

        async open(): Promise<void> {
            this.isOpen = true;
            this.roots = [];
            this.listing = null;
            this.selectedPath = null;
            this.status = 'Loading available locations…';
            this.loading = true;

            try {
                this.roots = await firstValueFrom(this.options.getRoots());

                if (this.roots.length > 0) {
                    await this.browse(this.roots[0].path);
                } else {
                    this.status = 'No browsable locations were found.';
                }
            } catch (error) {
                this.status = getExplorerErrorMessage(error);
            } finally {
                this.loading = false;
            }
        }

        close(): void {
            this.isOpen = false;
        }

        private browseRequest = 0;

        async browse(path: string): Promise<void> {
            const request = ++this.browseRequest;

            this.loading = true;
            this.status = 'Reading directory…';
            this.selectedPath = null;

            try {
                const listing = await firstValueFrom(this.options.browse(path));

                if (request !== this.browseRequest) return;

                this.listing = listing;
                this.status = this.options.describe(listing);

                if (this.options.selectCurrentPath)
                    this.selectedPath = listing.currentPath;
            } catch (error) {
                if (request !== this.browseRequest) return;

                this.listing = null;
                this.status = getExplorerErrorMessage(error);
            } finally {
                if (request === this.browseRequest)
                    this.loading = false;
            }
        }

        selectPath(path: string, name: string): void {
            this.selectedPath = path;
            this.status = `Selected: ${name}`;
        }

        async goUp(): Promise<void> {
            const parent = this.listing?.parentPath;
            if (parent)
                await this.browse(parent);
        }

    }

    export function useExplorer<TListing extends ExplorerListingBase>(
        options: ExplorerOptions<TListing>
    ): ExplorerState<TListing> {
        return new ExplorerState(options);
    }

    export function getExplorerErrorMessage(error: unknown): string {
        const value = error as { error?: { message?: string; title?: string }; message?: string };
        return value?.error?.message ?? value?.error?.title ?? value?.message ?? 'Request failed.';
    }
