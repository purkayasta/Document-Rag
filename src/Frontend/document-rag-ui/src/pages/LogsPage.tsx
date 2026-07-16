import { useEffect, useRef, useState } from "react";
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
  const bottomRef = useRef<HTMLDivElement>(null);

  useEffect(
    () => logService.stream((entry) => setLogs((prev) => [...prev.slice(-999), entry])),
    [],
  );

  const shown = filter ? logs.filter((l) => l.level === filter) : logs;

  useEffect(() => {
    bottomRef.current?.scrollIntoView({ behavior: "smooth" });
  }, [shown.length]);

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
              <span className={levelColor[l.level]}>{l.message}</span>
            </div>
          ))}
          <div ref={bottomRef} />
        </div>
      </ScrollArea>
    </div>
  );
}
