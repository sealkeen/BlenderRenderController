export interface RenderOptions {
    blenderExe: string;
    scenePath: string;
    outputPattern: string;
    outputExtension: string;
    framePadding: number;
    frameStart: number;
    frameEnd: number;
    chunkSize: number;
    maxSamples: number;
    renderEngine: string;
    imageFormat: string;
    maxRetries: number;
    retryDelaySeconds: number;
    gpuBackend: string;
    overwrite: boolean;
}

export interface RenderRunPreset {
    blenderExecutable: string;
    scene: string;
    outputPattern: string;
    startFrames: number[];
    endFrames: number[];
    samples: number[];
}

export interface RenderConfiguration {
    options: RenderOptions;
    runHistory: RenderRunPreset[];
    runningJobs: RenderJob[];
}

export interface RenderJob {
    id: string;
    status: number | string;
    currentChunk: number;
    totalChunks: number;
    error?: string | null;
    parameters: RenderOptions;
}

export interface RenderLogEntry {
    timestamp: string;
    kind: number | string;
    message: string;
}

export interface SystemLoadSnapshot {
    cpuLoad5LastSecsAvg?: number | null;
    gpuLoad5LastSecsAvg?: number | null;
    vramUsedMb?: number | null;
}

export interface RenderFolderEntry { folder: string; renderResults: string[]; }

export interface RenderResultsData {
    selectedFolder?: string | null;
    scenes: { scene: string; renderResults: string[] }[];
    selectedScene: string | null;
    selectedResult: string | null;
    pagedResults: string[];
    page: number;
    pageSize: number;
    totalPages: number;
    totalResults: number;
}

export interface BlendExplorerEntry {
    name: string;
    path: string;
    kind: string;
}

export interface BlendExplorerRoot {
    name: string;
    path: string;
}

export interface BlendExplorerListing {
    currentPath: string;
    parentPath: string | null;
    directories: BlendExplorerEntry[];
    blendFiles: BlendExplorerEntry[];
}

export interface FolderExplorerListing {
    currentPath: string;
    parentPath: string | null;
    directories: BlendExplorerEntry[];
}

export interface BlendExplorerImportResult {
    scene: string;
    outputDirectory: string;
    importedCount: number;
    files: string[];
}
