import { Injectable } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';
import {
    BlendExplorerImportResult,
    BlendExplorerListing,
    BlendExplorerRoot,
    FolderExplorerListing
} from '../models/render.models';

@Injectable({ providedIn: 'root' })
export class BlendExplorerService {
    constructor(private readonly http: HttpClient) {}

    getRoots(): Observable<BlendExplorerRoot[]> {
        return this.http.get<BlendExplorerRoot[]>('/BlendExplorer/roots');
    }

    browse(path: string): Observable<BlendExplorerListing> {
        return this.http.get<BlendExplorerListing>('/BlendExplorer/browse', { params: { path } });
    }

    importProject(blendFilePath: string): Observable<BlendExplorerImportResult> {
        return this.http.post<BlendExplorerImportResult>('/BlendExplorer/import', { blendFilePath });
    }

    browseFolder(path: string): Observable<FolderExplorerListing> {
        return this.http.get<FolderExplorerListing>(
            '/BlendExplorer/browse-folder',
            { params: { path } }
        );
    }

    importFolder(path: string): Observable<BlendExplorerImportResult> {
        return this.http.post<BlendExplorerImportResult>(
            '/BlendExplorer/import-folder',
            { folderFilePath: path }
        );
    }
}
