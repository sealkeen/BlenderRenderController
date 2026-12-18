import { Injectable } from '@angular/core';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Observable, catchError, of } from 'rxjs';

import {
    CheckBlenderRequest,
    CheckBlenderResponse,
    WelcomeData
} from '../models/welcome.models';

@Injectable({
    providedIn: 'root'
})
export class WelcomeService {
    private readonly baseUrl = '/Welcome';

    constructor(private readonly http: HttpClient) {}

    getWelcomeData(): Observable<WelcomeData> {
        return this.http.get<WelcomeData>(`${this.baseUrl}/data`);
    }

    checkBlender(path: string): Observable<CheckBlenderResponse> {
        const request: CheckBlenderRequest = { path };

        return this.http
            .post<CheckBlenderResponse>(
                `${this.baseUrl}/check-blender`,
                request
            )
            .pipe(
                catchError((error: HttpErrorResponse) => {
                    const response = error.error;

                    if (response && typeof response.available === 'boolean') {
                        return of(response as CheckBlenderResponse);
                    }

                    return of({
                        available: false,
                        message: error.message || 'The Blender executable check failed.'
                    });
                })
            );
    }
}