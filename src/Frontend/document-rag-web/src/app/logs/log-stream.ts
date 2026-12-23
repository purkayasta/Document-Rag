import { DestroyRef, Injectable, inject, signal } from '@angular/core';
import { API_BASE } from '../core/api-error';
import type { LogEntry } from '../core/models';

export type StreamStatus = 'connecting' | 'live' | 'reconnecting';

/** A log entry with an id that stays unique even when the API restarts and numbers entries from 1 again. */
export interface ConsoleEntry extends LogEntry {
  uid: number;
}

/** Most entries kept in memory, and most held while paused. */
const MAX_ENTRIES = 3000;
const RETRY_MIN_MS = 1000;
const RETRY_MAX_MS = 15000;

/**
 * The live log feed over SSE: the server first replays its in-memory buffer, then streams new entries. It resumes a
 * reconnect exactly where it left off (Last-Event-ID, or ?since= on a connection we open ourselves),
 * so entries arrive once and in order. Provided by the logs page: the connection closes with the page.
 */
@Injectable()
export class LogStream {
  private source: EventSource | null = null;
  private retryTimer: ReturnType<typeof setTimeout> | undefined;
  private retryDelay = RETRY_MIN_MS;
  private destroyed = false;
  /** Sequence of the last entry received; where a reconnect resumes. */
  private lastSequence: number | null = null;
  private nextUid = 1;
  private held: ConsoleEntry[] = [];

  readonly entries = signal<ConsoleEntry[]>([]);
  readonly status = signal<StreamStatus>('connecting');
  readonly paused = signal(false);
  /** Entries that arrived while paused, shown once the feed resumes. */
  readonly heldCount = signal(0);

  constructor() {
    this.connect();
    inject(DestroyRef).onDestroy(() => {
      this.destroyed = true;
      clearTimeout(this.retryTimer);
      this.source?.close();
    });
  }

  pause(): void {
    this.paused.set(true);
  }

  resume(): void {
    this.paused.set(false);
    this.append(this.held);
    this.held = [];
    this.heldCount.set(0);
  }

  clearEntries(): void {
    this.entries.set([]);
    this.held = [];
    this.heldCount.set(0);
  }

  private connect(): void {
    // EventSource's own retries resume via Last-Event-ID; a fresh connection we open ourselves says where to resume.
    const resume = this.lastSequence !== null ? `?since=${this.lastSequence}` : '';
    const source = new EventSource(`${API_BASE}/logs/stream${resume}`);
    this.source = source;
    source.onopen = () => {
      this.status.set('live');
      this.retryDelay = RETRY_MIN_MS;
    };
    source.onerror = () => {
      this.status.set('reconnecting');
      // EventSource retries network drops itself, but gives up for good on an error response
      // (e.g. the dev proxy's 502 while the API restarts) — reconnect by hand in that case.
      if (source.readyState === EventSource.CLOSED) this.scheduleReconnect();
    };
    source.onmessage = (event: MessageEvent<string>) => {
      try {
        this.receive(JSON.parse(event.data) as LogEntry);
      } catch {
        // Skip a malformed frame rather than breaking the feed.
      }
    };
  }

  private scheduleReconnect(): void {
    if (this.destroyed) return;
    clearTimeout(this.retryTimer);
    this.retryTimer = setTimeout(() => this.connect(), this.retryDelay);
    this.retryDelay = Math.min(this.retryDelay * 2, RETRY_MAX_MS);
  }

  private receive(entry: LogEntry): void {
    this.lastSequence = entry.sequence;
    const consoleEntry: ConsoleEntry = { ...entry, uid: this.nextUid++ };
    if (this.paused()) {
      this.held.push(consoleEntry);
      if (this.held.length > MAX_ENTRIES) this.held.shift();
      this.heldCount.set(this.held.length);
    } else {
      this.append([consoleEntry]);
    }
  }

  private append(batch: ConsoleEntry[]): void {
    if (batch.length === 0) return;
    this.entries.update((list) => {
      const next = list.concat(batch);
      return next.length > MAX_ENTRIES ? next.slice(next.length - MAX_ENTRIES) : next;
    });
  }
}
