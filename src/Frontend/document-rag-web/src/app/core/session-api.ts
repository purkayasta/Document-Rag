import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { API_BASE } from './api-error';
import type { CreatedSession, Message, Paged, RenamedSession, SessionListItem } from './models';

@Injectable({ providedIn: 'root' })
export class SessionApi {
  private readonly http = inject(HttpClient);

  getSessionsPage(page: number, pageSize = 20): Promise<Paged<SessionListItem>> {
    return firstValueFrom(
      this.http.get<Paged<SessionListItem>>(`${API_BASE}/sessions`, { params: { page, pageSize } }),
    );
  }

  createSession(): Promise<CreatedSession> {
    return firstValueFrom(this.http.post<CreatedSession>(`${API_BASE}/sessions`, null));
  }

  renameSession(id: number, title: string): Promise<RenamedSession> {
    return firstValueFrom(this.http.patch<RenamedSession>(`${API_BASE}/sessions/${id}`, { title }));
  }

  generateSessionTitle(id: number): Promise<RenamedSession> {
    return firstValueFrom(this.http.post<RenamedSession>(`${API_BASE}/sessions/${id}/title`, null));
  }

  deleteSession(id: number): Promise<void> {
    return firstValueFrom(this.http.delete<void>(`${API_BASE}/sessions/${id}`));
  }

  getMessages(sessionId: number): Promise<Message[]> {
    return firstValueFrom(this.http.get<Message[]>(`${API_BASE}/sessions/${sessionId}/messages`));
  }
}
