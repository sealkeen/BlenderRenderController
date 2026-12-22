import { Routes } from '@angular/router';
import { Welcome } from './welcome/welcome';
import { Render } from './render/render';
import { RenderResults } from './render-results/render-results';

export const routes: Routes = [
    { path: 'Welcome', component: Welcome },
    { path: 'Render', component: Render },
    { path: 'RenderResults', component: RenderResults },
    { path: '', redirectTo: 'Welcome', pathMatch: 'full' },
    { path: '**', redirectTo: 'Welcome' }
];
