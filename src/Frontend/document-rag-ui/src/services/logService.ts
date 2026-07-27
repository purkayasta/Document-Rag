import { http } from "@/services/http";

export interface LogEntry {
  sequence: number;
  timestamp: string;
  level: string;
  category: string;
  message: string;
  exception?: string | null;
  sessionId?: number | null;
  sessionName?: string | null;
}

export const logService = {
  stream(onLog: (entry: LogEntry) => void): () => void {
    const es = new EventSource("/api/logs/stream");
    es.onmessage = (e) => onLog(JSON.parse(e.data) as LogEntry);
    return () => es.close();
  },

  since: (cursor: number): Promise<{ cursor: number; entries: LogEntry[] }> =>
    http(`/logs?since=${cursor}`),
};
