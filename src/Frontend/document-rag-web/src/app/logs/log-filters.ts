import type { LogEntry } from '../core/models';

/** "`key` is (or, when `exclude`, is not) `value`" — applied in the browser to what's already received. */
export interface ValueFilter {
  key: string;
  value: string;
  exclude: boolean;
}

/** Fields every entry has, filterable alongside its properties. */
export const CATEGORY_KEY = 'Category';

/** The text value of a filter key on an entry: a property, or the category; undefined when absent. */
export function getFieldValue(entry: LogEntry, key: string): string | undefined {
  if (key in entry.properties) return entry.properties[key];
  return key === CATEGORY_KEY ? entry.category : undefined;
}

export function matchesValueFilters(entry: LogEntry, filters: readonly ValueFilter[]): boolean {
  return filters.every((f) => (getFieldValue(entry, f.key) === f.value) !== f.exclude);
}

/** Free-text match over the message, category, property values and exception (query already lower-cased). */
export function matchesText(entry: LogEntry, query: string): boolean {
  if (query === '') return true;
  return (
    entry.message.toLowerCase().includes(query) ||
    entry.category.toLowerCase().includes(query) ||
    Object.values(entry.properties).some((v) => v.toLowerCase().includes(query)) ||
    (entry.exception?.toLowerCase().includes(query) ?? false)
  );
}

export function isSameFilter(a: ValueFilter, b: ValueFilter): boolean {
  return a.key === b.key && a.value === b.value;
}

/** Every filter key seen, with its distinct values most-common first — for the "Add filter" picker. */
export function collectFilterOptions(entries: readonly LogEntry[]): Map<string, string[]> {
  const counts = new Map<string, Map<string, number>>();
  const count = (key: string, value: string) => {
    let values = counts.get(key);
    if (!values) counts.set(key, (values = new Map()));
    values.set(value, (values.get(value) ?? 0) + 1);
  };
  for (const entry of entries) {
    count(CATEGORY_KEY, entry.category);
    for (const [key, value] of Object.entries(entry.properties)) count(key, value);
  }
  return new Map(
    [...counts.entries()]
      .sort(([a], [b]) => a.localeCompare(b))
      .map(([key, values]) => [
        key,
        [...values.entries()].sort((a, b) => b[1] - a[1]).map(([v]) => v),
      ]),
  );
}
