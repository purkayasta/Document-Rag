import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  afterRenderEffect,
  computed,
  debounced,
  inject,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import { DecimalPipe } from '@angular/common';
import type { LogEntry, LogGroup } from '../core/models';
import { Icon } from '../shared/icon';
import {
  type ValueFilter,
  collectFilterOptions,
  isSameFilter,
  matchesText,
  matchesValueFilters,
} from './log-filters';
import { LOG_LEVELS, getLevelInfo } from './log-levels';
import { LogRow } from './log-row';
import { LogStream } from './log-stream';

/** Scrolled further than this from the top counts as "reading older entries". */
const AT_TOP_THRESHOLD_PX = 24;
/** Browsers without scroll anchoring (Safari) get the reader's place kept by script. */
const ANCHORS_NATIVELY = typeof CSS !== 'undefined' && CSS.supports('overflow-anchor', 'auto');

type GroupView = LogGroup | 'All';
/** The preset views; Application (what the app does for the user) is the default. */
const GROUP_VIEWS: readonly GroupView[] = ['Application', 'System', 'All'];

function formatEntryAsLine(entry: LogEntry): string {
  const line = `${entry.timestamp} [${getLevelInfo(entry.level).short}] ${entry.category}: ${entry.message}`;
  return entry.exception ? `${line}\n${entry.exception}` : line;
}

@Component({
  selector: 'app-logs-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Icon, DecimalPipe, LogRow],
  providers: [LogStream],
  templateUrl: './logs-page.html',
  styleUrl: './logs-page.scss',
})
export class LogsPage {
  protected readonly stream = inject(LogStream);
  protected readonly levels = LOG_LEVELS;
  protected readonly groupViews = GROUP_VIEWS;
  protected readonly groupView = signal<GroupView>('Application');

  protected readonly hiddenLevels = signal<ReadonlySet<string>>(new Set());
  protected readonly filters = signal<readonly ValueFilter[]>([]);
  protected readonly query = signal('');
  private readonly settledQuery = debounced(() => this.query().trim().toLowerCase(), 150);

  // "Add filter" picker.
  protected readonly pickerOpen = signal(false);
  protected readonly pickerKey = signal('');
  protected readonly pickerValue = signal('');

  protected readonly atTop = signal(true);
  private readonly console = viewChild.required<ElementRef<HTMLElement>>('console');
  private previousScrollHeight = 0;

  /** Entries in the selected group; every other count, option and filter works on these. */
  protected readonly groupEntries = computed(() => {
    const view = this.groupView();
    const entries = this.stream.entries();
    return view === 'All' ? entries : entries.filter((e) => e.group === view);
  });

  protected readonly levelCounts = computed(() => {
    const counts = new Map<string, number>();
    for (const entry of this.groupEntries())
      counts.set(entry.level, (counts.get(entry.level) ?? 0) + 1);
    return counts;
  });

  protected readonly filterOptions = computed(() => collectFilterOptions(this.groupEntries()));
  protected readonly filterKeys = computed(() => [...this.filterOptions().keys()]);
  protected readonly pickerValues = computed(() =>
    (this.filterOptions().get(this.pickerKey()) ?? []).slice(0, 100),
  );

  /** Conversation names seen in the log, to label SessionId filters. */
  private readonly sessionNames = computed(() => {
    const names = new Map<string, string>();
    for (const entry of this.stream.entries())
      if (entry.sessionId != null && entry.sessionName)
        names.set(String(entry.sessionId), entry.sessionName);
    return names;
  });

  /** Newest first. */
  protected readonly visibleEntries = computed(() => {
    const hidden = this.hiddenLevels();
    const filters = this.filters();
    const query = this.settledQuery.hasValue() ? this.settledQuery.value() : '';
    const visible = this.groupEntries().filter(
        (e) => !hidden.has(e.level) && matchesValueFilters(e, filters) && matchesText(e, query),
      );
    return visible.reverse();
  });

  protected readonly isFiltered = computed(
    () => this.hiddenLevels().size > 0 || this.filters().length > 0 || this.query().trim() !== '',
  );

  constructor() {
    // New entries go on top. While the reader is down the list reading, keep what they're looking at
    // in place — browsers with scroll anchoring do this themselves.
    afterRenderEffect(() => {
      this.visibleEntries();
      const el = this.console().nativeElement;
      if (!ANCHORS_NATIVELY && !untracked(this.atTop))
        el.scrollTop += el.scrollHeight - this.previousScrollHeight;
      this.previousScrollHeight = el.scrollHeight;
    });
  }

  protected toggleLevel(level: string): void {
    this.hiddenLevels.update((current) => {
      const next = new Set(current);
      if (!next.delete(level)) next.add(level);
      return next;
    });
  }

  protected addFilter(filter: ValueFilter): void {
    this.filters.update((list) => [...list.filter((f) => !isSameFilter(f, filter)), filter]);
  }

  protected removeFilter(filter: ValueFilter): void {
    this.filters.update((list) => list.filter((f) => !isSameFilter(f, filter)));
  }

  protected invertFilter(filter: ValueFilter): void {
    this.filters.update((list) =>
      list.map((f) => (isSameFilter(f, filter) ? { ...f, exclude: !f.exclude } : f)),
    );
  }

  /** How a filter reads on its chip; conversation ids show the conversation's name when known. */
  protected describeValue(filter: ValueFilter): string {
    const name = filter.key === 'SessionId' ? this.sessionNames().get(filter.value) : undefined;
    return name ? `${filter.value} (${name})` : filter.value;
  }

  protected openPicker(): void {
    const firstKey = this.filterKeys()[0] ?? '';
    this.pickerKey.set(firstKey);
    this.pickerValue.set(this.filterOptions().get(firstKey)?.[0] ?? '');
    this.pickerOpen.set(true);
  }

  protected pickKey(key: string): void {
    this.pickerKey.set(key);
    this.pickerValue.set(this.filterOptions().get(key)?.[0] ?? '');
  }

  protected addPickedFilter(exclude: boolean): void {
    if (this.pickerKey() === '') return;
    this.addFilter({ key: this.pickerKey(), value: this.pickerValue(), exclude });
    this.pickerOpen.set(false);
  }

  protected clearFilters(): void {
    this.hiddenLevels.set(new Set());
    this.filters.set([]);
    this.query.set('');
  }

  protected onScroll(): void {
    this.atTop.set(this.console().nativeElement.scrollTop < AT_TOP_THRESHOLD_PX);
  }

  protected jumpToLatest(): void {
    this.console().nativeElement.scrollTo({ top: 0, behavior: 'smooth' });
    this.atTop.set(true);
  }

  /** Downloads what's shown, oldest first like a log file. */
  protected downloadVisibleEntries(): void {
    const text = [...this.visibleEntries()].reverse().map(formatEntryAsLine).join('\n');
    const url = URL.createObjectURL(new Blob([text], { type: 'text/plain' }));
    const link = document.createElement('a');
    link.href = url;
    link.download = `document-rag-${new Date().toISOString().replace(/[:.]/g, '-')}.log`;
    link.click();
    URL.revokeObjectURL(url);
  }
}
