import { useEffect, useState } from "react";
import { logService, type LogEntry } from "@/services/logService";
import { ScrollArea } from "@/components/ui/scroll-area";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";

const levelColor: Record<string, string> = {
  Error: "text-red-500",
  Warning: "text-amber-500",
  Information: "text-foreground",
  Debug: "text-muted-foreground",
  Trace: "text-muted-foreground",
};

export function LogsPage() {
  const [logs, setLogs] = useState<LogEntry[]>([]);
  const [filter, setFilter] = useState<string | null>(null);
  const [sessionFilter, setSessionFilter] = useState<number | null>(null);

  useEffect(
    () => logService.stream((entry) => setLogs((prev) => [entry, ...prev.slice(0, 999)])),
    [],
  );

  const sessions = [
    ...new Map(
      logs
        .filter((l) => l.sessionId != null)
        .map((l) => [l.sessionId, l.sessionName || `Session ${l.sessionId}`] as const),
    ),
  ];

  const shown = logs
    .filter((l) => !filter || l.level === filter)
    .filter((l) => sessionFilter == null || l.sessionId === sessionFilter);

  return (
    <div className="flex h-full flex-col gap-2 p-4">
      <div className="flex flex-wrap items-center gap-2">
        {["Error", "Warning", "Information", "Debug"].map((lvl) => (
          <Button
            key={lvl}
            size="sm"
            variant={filter === lvl ? "default" : "outline"}
            onClick={() => setFilter(filter === lvl ? null : lvl)}
          >
            {lvl}
          </Button>
        ))}
        {sessions.length > 0 && (
          <>
            <span className="mx-1 text-muted-foreground">|</span>
            {sessions.map(([id, name]) => (
              <Button
                key={id}
                size="sm"
                variant={sessionFilter === id ? "default" : "outline"}
                onClick={() => setSessionFilter(sessionFilter === id ? null : id!)}
              >
                {name}
              </Button>
            ))}
          </>
        )}
        <Button size="sm" variant="ghost" onClick={() => setLogs([])}>
          Clear
        </Button>
      </div>

      <ScrollArea className="flex-1 rounded-md border font-mono text-xs">
        <div className="p-3">
          {shown.map((l) => (
            <div key={l.sequence} className="flex flex-wrap gap-2 py-0.5">
              <span className="text-muted-foreground">{new Date(l.timestamp).toLocaleTimeString()}</span>
              <Badge variant="outline" className={levelColor[l.level]}>
                {l.level}
              </Badge>
              <span className="text-muted-foreground">{l.category}</span>
              {l.sessionId != null && (
                <Badge variant="secondary">{l.sessionName || `Session ${l.sessionId}`}</Badge>
              )}
              <div className="flex min-w-0 flex-col">
                <span className={levelColor[l.level]}>{l.message}</span>
                {l.exception && (
                  <pre className="mt-0.5 whitespace-pre-wrap text-muted-foreground">{l.exception}</pre>
                )}
              </div>
            </div>
          ))}
        </div>
      </ScrollArea>
    </div>
  );
}
