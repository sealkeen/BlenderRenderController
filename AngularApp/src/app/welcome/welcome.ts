import { Component, OnInit } from '@angular/core';
import { FormsModule } from '@angular/forms';

import { WelcomeService } from '../services/welcome.service';

@Component({
    selector: 'app-welcome',
    standalone: true,
    imports: [FormsModule],
    templateUrl: './welcome.html',
    styleUrl: './welcome.scss'
})
export class Welcome implements OnInit {
    assemblyVersion = 'Unknown';
    blenderExecutablePath = '';
    projects: string[] = [];

    checkingBlender = false;
    checkSucceeded = false;
    checkFailed = false;

    checkStatus = 'No executable check performed in this session.';

    constructor(private readonly welcomeService: WelcomeService) {}

    ngOnInit(): void {
        this.loadWelcomeData();
    }

    loadWelcomeData(): void {
        this.welcomeService.getWelcomeData().subscribe({
            next: data => {
                this.assemblyVersion = data.assemblyVersion;
                this.blenderExecutablePath = data.blenderExecutablePath;
                this.projects = data.projects ?? [];
            },
            error: () => {
                this.checkFailed = true;
                this.checkStatus = 'Could not load Welcome page data from the server.';
            }
        });
    }

    checkBlenderExecutable(): void {
        if (this.checkingBlender)
            return;

        this.checkSucceeded = false;
        this.checkFailed = false;
        this.checkingBlender = true;
        this.checkStatus = 'Checking Blender executable...';

        this.welcomeService.checkBlender(this.blenderExecutablePath).subscribe({
            next: response => {
                this.checkingBlender = false;

                this.checkSucceeded = response.available;
                this.checkFailed = !response.available;
                this.checkStatus = response.message;

                if (response.available && response.path)
                    this.blenderExecutablePath = response.path;
            }
        });
    }

    getProjectName(path: string): string {
        return path.split(/[\\/]/).pop() || path;
    }

    getProjectResultsUrl(path: string): string {
        return `/RenderResults?scene=${encodeURIComponent(path)}`;
    }
}