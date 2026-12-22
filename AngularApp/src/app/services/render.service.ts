import { Injectable } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';
import {
    RenderConfiguration,
    RenderJob,
    RenderLogEntry,
    RenderOptions,
    RenderRunPreset,
    RenderResultsData,
    RenderFolderEntry,
    SystemLoadSnapshot
} from '../models/render.models';

@Injectable({ providedIn: 'root' })
export class RenderService {
    constructor(private readonly http: HttpClient) {}

    getConfiguration(): Observable<RenderConfiguration> {
        return this.http.get<RenderConfiguration>('/Render/configuration');
    }

    start(options: RenderOptions): Observable<{ id: string; runHistory: RenderRunPreset[] }> {
        return this.http.post<{ id: string; runHistory: RenderRunPreset[] }>('/Render/start', options);
    }

    getRunning(): Observable<RenderJob[]> {
        return this.http.get<RenderJob[]>('/Render/running', { params: { _: Date.now() } });
    }

    getJob(id: string): Observable<RenderJob> {
        return this.http.get<RenderJob>(`/Render/jobs/${id}`, { params: { _: Date.now() } });
    }

    getLogs(id: string): Observable<RenderLogEntry[]> {
        return this.http.get<RenderLogEntry[]>(`/Render/jobs/${id}/logs`, {
            params: { take: 8000, _: Date.now() }
        });
    }

    getSystemLoads(id: string): Observable<SystemLoadSnapshot> {
        return this.http.get<SystemLoadSnapshot>(`/Render/jobs/${id}/system-loads`, {
            params: { _: Date.now() }
        });
    }

    stop(id: string): Observable<unknown> {
        return this.http.post(`/Render/jobs/${id}/stop`, {});
    }

    getRenderFolders(): Observable<RenderFolderEntry[]> {
        return this.http.get<RenderFolderEntry[]>('/RenderResults/folders');
    }

    getSceneMediaUrl(scene: string, path: string): string {
        return `/RenderResults/media?scene=${encodeURIComponent(scene)}&path=${encodeURIComponent(path)}`;
    }

    getFolderMediaUrl(folder: string, path: string): string {
        return `/RenderResults/folder-media?folder=${encodeURIComponent(folder)}&path=${encodeURIComponent(path)}`;
    }

    getResults(params: {
        scene?: string | null;
        result?: string | null;
        page?: number;
        pageSize?: number;
        source?: 'scene' | 'folder';
        folder?: string | null;
    }): Observable<RenderResultsData> {
        return this.http.get<RenderResultsData>('/RenderResults/data', { params: {
            ...(params.scene ? { scene: params.scene } : {}),
            ...(params.result ? { result: params.result } : {}),
            ...(params.source ? { source: params.source } : {}),
            ...(params.folder ? { folder: params.folder } : {}),
            ...(params.page ? { page: params.page } : {}),
            pageSize: params.pageSize ?? 25
        }});
    }
}
