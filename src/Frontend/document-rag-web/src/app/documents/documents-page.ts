import {
  ChangeDetectionStrategy,
  Component,
  effect,
  inject,
  signal,
  untracked,
} from '@angular/core';
import { DatePipe, DecimalPipe } from '@angular/common';
import { httpResource } from '@angular/common/http';
import { API_BASE } from '../core/api-error';
import type { DocumentSummary, IngestionStats } from '../core/models';
import { ConfirmDialog } from '../shared/confirm-dialog';
import { Icon } from '../shared/icon';
import { ALLOWED_EXTENSIONS, DocumentsStore } from './documents-store';

const STATUS_LABELS: Record<DocumentSummary['status'], string> = {
  Pending: 'Queued',
  Processing: 'Indexing',
  Completed: 'Ready',
  Failed: 'Failed',
};

@Component({
  selector: 'app-documents-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Icon, ConfirmDialog, DatePipe, DecimalPipe],
  providers: [DocumentsStore],
  templateUrl: './documents-page.html',
  styleUrl: './documents-page.scss',
})
export class DocumentsPage {
  protected readonly store = inject(DocumentsStore);
  protected readonly accept = ALLOWED_EXTENSIONS.join(',');
  protected readonly statusLabels = STATUS_LABELS;

  /** Ingestion counters since the API started; re-read whenever the document list changes. */
  protected readonly stats = httpResource<IngestionStats>(() => `${API_BASE}/documents/stats`);

  protected readonly dragging = signal(false);
  protected readonly pendingDelete = signal<DocumentSummary | null>(null);
  protected readonly confirmOpen = signal(false);

  constructor() {
    // reload() keeps the current numbers on screen while fresh ones load, unlike a changing request.
    effect(() => {
      if (this.store.version() > 1) untracked(() => this.stats.reload());
    });
  }

  protected onFilesPicked(input: HTMLInputElement): void {
    if (input.files) void this.store.uploadDocuments([...input.files]);
    input.value = '';
  }

  protected onDragOver(event: DragEvent): void {
    event.preventDefault();
    this.dragging.set(true);
  }

  protected onDragLeave(event: DragEvent): void {
    const zone = event.currentTarget as HTMLElement;
    if (!zone.contains(event.relatedTarget as Node | null)) this.dragging.set(false);
  }

  protected onDrop(event: DragEvent): void {
    event.preventDefault();
    this.dragging.set(false);
    const files = event.dataTransfer?.files;
    if (files && files.length > 0) void this.store.uploadDocuments([...files]);
  }

  protected askToDelete(document: DocumentSummary): void {
    this.pendingDelete.set(document);
    this.confirmOpen.set(true);
  }

  protected deletePendingDocument(): void {
    const document = this.pendingDelete();
    if (document !== null) void this.store.deleteDocument(document);
  }
}
