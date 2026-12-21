import { provideHttpClient, withXhr } from '@angular/common/http';
import {
  type ApplicationConfig,
  provideBrowserGlobalErrorListeners,
  provideZonelessChangeDetection,
} from '@angular/core';
import { provideRouter, withComponentInputBinding } from '@angular/router';
import { routes } from './app.routes';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    // Zoneless is Angular's default; stated explicitly so it's clear no zone.js is involved.
    provideZonelessChangeDetection(),
    provideRouter(routes, withComponentInputBinding()),
    // XHR rather than the default fetch backend: only XHR reports upload progress for document uploads.
    // Chat replies stream through `fetch` directly (see ChatStream).
    provideHttpClient(withXhr()),
  ],
};
