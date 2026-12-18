export interface WelcomeData {
    blenderExecutablePath: string;
    assemblyVersion: string;
    projects: string[];
}

export interface CheckBlenderRequest {
    path: string;
}

export interface CheckBlenderResponse {
    available: boolean;
    path?: string;
    message: string;
}