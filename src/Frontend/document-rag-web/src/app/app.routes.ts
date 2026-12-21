import type { CanMatchFn, Routes } from '@angular/router';

/** `/chat/abc` falls through to the not-found page instead of loading forever. */
const hasNumericSessionId: CanMatchFn = (_route, segments) => /^\d+$/.test(segments[1]?.path ?? '');

// Every page is lazy-loaded so each ships in its own chunk.
export const routes: Routes = [
  {
    path: '',
    title: 'New chat - Document Rag',
    loadComponent: () => import('./chat/chat-page').then((m) => m.ChatPage),
  },
  {
    path: 'chat/:sessionId',
    title: 'Chat - Document Rag',
    canMatch: [hasNumericSessionId],
    loadComponent: () => import('./chat/chat-page').then((m) => m.ChatPage),
  },
  {
    path: 'documents',
    title: 'Documents - Document Rag',
    loadComponent: () => import('./documents/documents-page').then((m) => m.DocumentsPage),
  },
  {
    path: 'logs',
    title: 'Logs - Document Rag',
    loadComponent: () => import('./logs/logs-page').then((m) => m.LogsPage),
  },
  {
    path: 'health',
    title: 'Health - Document Rag',
    loadComponent: () => import('./health/health-page').then((m) => m.HealthPage),
  },
  {
    path: '**',
    title: 'Not found - Document Rag',
    loadComponent: () => import('./not-found/not-found-page').then((m) => m.NotFoundPage),
  },
];
