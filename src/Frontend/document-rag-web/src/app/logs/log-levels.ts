/** Serilog's levels, least to most severe. Each has its own colour (`--lvl-<key>` in logs-page.scss). */
export const LOG_LEVELS = [
  { level: 'Verbose', short: 'VRB', label: 'Verbose', key: 'verbose' },
  { level: 'Debug', short: 'DBG', label: 'Debug', key: 'debug' },
  { level: 'Information', short: 'INF', label: 'Info', key: 'information' },
  { level: 'Warning', short: 'WRN', label: 'Warning', key: 'warning' },
  { level: 'Error', short: 'ERR', label: 'Error', key: 'error' },
  { level: 'Fatal', short: 'FTL', label: 'Fatal', key: 'fatal' },
] as const;

export type LogLevelInfo = (typeof LOG_LEVELS)[number];

const BY_LEVEL = new Map<string, LogLevelInfo>(LOG_LEVELS.map((l) => [l.level, l]));

/** The level's display details; unknown levels are shown like Verbose. */
export function getLevelInfo(level: string): LogLevelInfo {
  return BY_LEVEL.get(level) ?? LOG_LEVELS[0];
}

/** `Document_Rag.Services.Chat.ChatService` → `ChatService`. */
export function getShortCategory(category: string): string {
  return category.slice(category.lastIndexOf('.') + 1);
}
