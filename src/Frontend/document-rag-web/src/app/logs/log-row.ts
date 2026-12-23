import { ChangeDetectionStrategy, Component, computed, input, output, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { Icon } from '../shared/icon';
import { CATEGORY_KEY, type ValueFilter } from './log-filters';
import { getLevelInfo, getShortCategory } from './log-levels';
import type { ConsoleEntry } from './log-stream';

/** One log entry: a compact line whose values can be clicked to filter, expanding to every property. */
@Component({
  selector: 'app-log-row',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Icon, DatePipe],
  templateUrl: './log-row.html',
  styleUrl: './log-row.scss',
  host: { '[attr.data-level]': 'level().key', '[class.open]': 'expanded()' },
})
export class LogRow {
  readonly entry = input.required<ConsoleEntry>();
  readonly filterAdded = output<ValueFilter>();

  protected readonly expanded = signal(false);
  protected readonly level = computed(() => getLevelInfo(this.entry().level));
  protected readonly shortCategory = computed(() => getShortCategory(this.entry().category) || '—');
  protected readonly properties = computed(() =>
    Object.entries(this.entry().properties).sort(([a], [b]) => a.localeCompare(b)),
  );
  protected readonly categoryKey = CATEGORY_KEY;

  protected addFilter(key: string, value: string, exclude = false): void {
    this.filterAdded.emit({ key, value, exclude });
  }
}
