import { Injectable, computed, inject, signal } from '@angular/core';
import { getErrorMessage } from './api-error';
import type { Paged, SessionListItem } from './models';
import { SessionApi } from './session-api';
import { ToastService } from './toast';

/** Title the backend gives a session until it is renamed or a title is generated. */
const DEFAULT_TITLE_PREFIX = 'New Conversation';

/** Conversation list shown in the sidebar, shared by every page. */
@Injectable({ providedIn: 'root' })
export class SessionStore {
  private readonly api = inject(SessionApi);
  private readonly toast = inject(ToastService);

  private readonly page = signal(1);
  private readonly totalPages = signal(1);

  readonly sessions = signal<SessionListItem[]>([]);
  readonly loading = signal(true);
  readonly hasMore = computed(() => this.page() < this.totalPages());

  constructor() {
    void this.refreshSessions().finally(() => this.loading.set(false));
  }

  /** Reloads the first page so the list reflects the server's order and titles. */
  async refreshSessions(): Promise<void> {
    try {
      this.showFirstPage(await this.api.getSessionsPage(1));
    } catch (error) {
      this.toast.error(getErrorMessage(error, 'Conversations could not be loaded.'));
    }
  }

  async loadMoreSessions(): Promise<void> {
    if (!this.hasMore()) return;
    try {
      const result = await this.api.getSessionsPage(this.page() + 1);
      this.sessions.update((list) => [...list, ...result.items]);
      this.page.set(result.page);
      this.totalPages.set(result.totalPages);
    } catch (error) {
      this.toast.error(getErrorMessage(error, 'More conversations could not be loaded.'));
    }
  }

  /** Creates a conversation and returns its id, or null when the server refused. */
  async createSession(): Promise<number | null> {
    try {
      const created = await this.api.createSession();
      await this.refreshSessions();
      return created.id;
    } catch (error) {
      this.toast.error(getErrorMessage(error, 'The conversation could not be created.'));
      return null;
    }
  }

  async renameSession(id: number, title: string): Promise<void> {
    try {
      await this.api.renameSession(id, title);
      await this.refreshSessions();
    } catch (error) {
      this.toast.error(getErrorMessage(error, 'The conversation could not be renamed.'));
    }
  }

  async deleteSession(id: number): Promise<boolean> {
    try {
      await this.api.deleteSession(id);
      await this.refreshSessions();
      return true;
    } catch (error) {
      this.toast.error(getErrorMessage(error, 'The conversation could not be deleted.'));
      return false;
    }
  }

  /** After a reply, asks the server for a title while the session still has the default one, then refreshes. */
  async refreshAfterReply(id: number): Promise<void> {
    const title = this.sessions().find((s) => s.id === id)?.title;
    if (title === undefined || title.startsWith(DEFAULT_TITLE_PREFIX)) {
      try {
        await this.api.generateSessionTitle(id);
      } catch {
        // Title generation is best-effort; the default title stays.
      }
    }
    await this.refreshSessions();
  }

  private showFirstPage(result: Paged<SessionListItem>): void {
    this.sessions.set(result.items);
    this.page.set(result.page);
    this.totalPages.set(result.totalPages);
  }
}
