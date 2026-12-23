import { HttpClient, HttpEventType } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { filter, firstValueFrom, map, tap } from 'rxjs';
import { API_BASE } from './api-error';
import type { DocumentSummary, Paged, UploadedDocument } from './models';

@Injectable({ providedIn: 'root' })
export class DocumentApi {
  private readonly http = inject(HttpClient);

  /** `isBackgroundPoll` marks the request so the server logs it as System rather than Application. */
  getDocumentsPage(
    page: number,
    { pageSize = 20, isBackgroundPoll = false }: { pageSize?: number; isBackgroundPoll?: boolean } = {},
  ): Promise<Paged<DocumentSummary>> {
    return firstValueFrom(
      this.http.get<Paged<DocumentSummary>>(`${API_BASE}/documents`, {
        params: { page, pageSize },
        headers: isBackgroundPoll ? { 'X-Poll': 'true' } : {},
      }),
    );
  }

  deleteDocument(id: number): Promise<void> {
    return firstValueFrom(this.http.delete<void>(`${API_BASE}/documents/${id}`));
  }

  retryDocument(id: number): Promise<void> {
    return firstValueFrom(this.http.post<void>(`${API_BASE}/documents/${id}/retry`, null));
  }

  /** Uploads one file, reporting progress as a 0–100 percentage. */
  uploadDocument(file: File, onProgress: (percent: number) => void): Promise<UploadedDocument> {
    const form = new FormData();
    form.append('file', file);
    return firstValueFrom(
      this.http
        .post<UploadedDocument>(`${API_BASE}/documents`, form, {
          reportProgress: true,
          observe: 'events',
        })
        .pipe(
          tap((event) => {
            if (event.type === HttpEventType.UploadProgress && event.total)
              onProgress(Math.round((event.loaded / event.total) * 100));
          }),
          filter((event) => event.type === HttpEventType.Response),
          map((event) => event.body as UploadedDocument),
        ),
    );
  }
}
