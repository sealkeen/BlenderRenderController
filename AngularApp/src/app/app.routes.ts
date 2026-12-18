import { Routes } from '@angular/router';
import { Welcome } from './welcome/welcome';

export const routes: Routes = [
    { path: 'Welcome', component: Welcome },
    { path: '', redirectTo: 'Welcome', pathMatch: 'full' }
];
