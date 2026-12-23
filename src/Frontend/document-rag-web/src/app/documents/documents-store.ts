import { Injectable, computed, effect, inject, signal } from '@angular/core';
import { getErrorMessage } from '../core/api-error';
import { DocumentApi } from '../core/document-api';
import type { DocumentSummary } from '../core/models';
import { ToastService } from '../core/toast';

export interface UploadInProgress {
  id: string;
  name: string;
  percent: number;
}

export const ALLOWED_EXTENSIONS = ['.pdf', '.docx', '.txt', '.md'];
export const MAX_UPLOAD_BYTES = 15 * 1024 * 1024;
const POLL_INTERVAL_MS = 2000;

/** Why a file can't be uploaded, or null when it can. Mirrors the API's own checks. */
export function getUploadProblem(file: File): string | null {
  const dot = file.name.lastIndexOf('.');
  const ext = dot === -1 ? '' : file.name.slice(dot).toLowerCase();
  if (!ALLOWED_EXTENSIONS.includes(ext))
    return `${file.name} isn’t a PDF, DOCX, TXT or Markdown file.`;
  if (file.size > MAX_UPLOAD_BYTES) return `${file.name} is larger than 15 MB.`;
  return null;
}

/** The documents page's state; provided by the page so it lives only while the page is open. */
@Injectable()
export class DocumentsStore {
  private readonly api = inject(DocumentApi);
  private readonly toast = inject(ToastService);

  private readonly loadedPages = signal(1);
  private readonly totalPages = signal(1);
  /** Bumped by every list request; only the latest one may apply its result. */
  private generation = 0;
  private reloadsInFlight = 0;

  readonly documents = signal<DocumentSummary[]>([]);
  readonly loading = signal(true);
  readonly uploads = signal<UploadInProgress[]>([]);
  readonly hasMore = computed(() => this.loadedPages() < this.totalPages());
  readonly hasInFlight = computed(() =>
    this.documents().some((d) => d.status === 'Pending' || d.status === 'Processing'),
  );
  /** Bumped after every change so dependants (the stats summary) can reload. */
  readonly version = signal(0);

  constructor() {
    void this.reloadDocuments().finally(() => this.loading.set(false));

    // Poll while anything is still being indexed, so status changes appear on their own.
    effect((onCleanup) => {
      if (!this.hasInFlight()) return;
      const timer = setInterval(() => void this.reloadDocuments(true), POLL_INTERVAL_MS);
      onCleanup(() => clearInterval(timer));
    });
  }

  async loadMoreDocuments(): Promise<void> {
    if (!this.hasMore()) return;
    const generation = ++this.generation;
    try {
      const result = await this.api.getDocumentsPage(this.loadedPages() + 1);
      if (generation !== this.generation) return;
      this.documents.update((list) => [...list, ...result.items]);
      this.loadedPages.set(result.page);
      this.totalPages.set(result.totalPages);
    } catch (error) {
      this.toast.error(getErrorMessage(error, 'More documents could not be loaded.'));
    }
  }

  async uploadDocuments(files: File[]): Promise<void> {
    await Promise.all(files.map((file) => this.uploadDocument(file)));
  }

  async deleteDocument(document: DocumentSummary): Promise<void> {
    try {
      await this.api.deleteDocument(document.id);
      this.toast.info(`Deleted ${document.fileName}.`);
      await this.reloadDocuments();
    } catch (error) {
      this.toast.error(getErrorMessage(error, `${document.fileName} could not be deleted.`));
    }
  }

  async retryDocument(document: DocumentSummary): Promise<void> {
    try {
      await this.api.retryDocument(document.id);
      await this.reloadDocuments();
    } catch (error) {
      this.toast.error(getErrorMessage(error, `${document.fileName} could not be queued again.`));
    }
  }

  private async uploadDocument(file: File): Promise<void> {
    const problem = getUploadProblem(file);
    if (problem !== null) {
      this.toast.error(problem);
      return;
    }

    const id = crypto.randomUUID();
    this.uploads.update((list) => [...list, { id, name: file.name, percent: 0 }]);
    try {
      await this.api.uploadDocument(file, (percent) =>
        this.uploads.update((list) => list.map((u) => (u.id === id ? { ...u, percent } : u))),
      );
      await this.reloadDocuments();
    } catch (error) {
      this.toast.error(getErrorMessage(error, `${file.name} could not be uploaded.`));
    } finally {
      this.uploads.update((list) => list.filter((u) => u.id !== id));
    }
  }

  /**
   * Re-fetches every page loaded so far, so a refresh keeps what the reader has scrolled through.
   * `quiet` is a background poll: skipped while a reload runs, and logged by the server as System.
   */
  private async reloadDocuments(quiet = false): Promise<void> {
    // A poll tick while a reload is still running would only supersede it; skip it instead.
    if (quiet && this.reloadsInFlight > 0) return;
    const generation = ++this.generation;
    this.reloadsInFlight++;
    try {
      const upTo = this.loadedPages();
      let items: DocumentSummary[] = [];
      let page = 1;
      let totalPages = 1;
      for (let p = 1; p <= upTo; p++) {
        const result = await this.api.getDocumentsPage(p, { isBackgroundPoll: quiet });
        items = items.concat(result.items);
        page = result.page;
        totalPages = result.totalPages;
        if (p >= result.totalPages) break;
      }
      // A newer reload or load-more started meanwhile; its result wins.
      if (generation !== this.generation) return;
      this.documents.set(items);
      this.loadedPages.set(Math.max(1, Math.min(page, totalPages)));
      this.totalPages.set(totalPages);
      this.version.update((v) => v + 1);
    } catch (error) {
      if (!quiet && generation === this.generation)
        this.toast.error(getErrorMessage(error, 'Documents could not be loaded.'));
    } finally {
      this.reloadsInFlight--;
    }
  }
}
