import { ScrollArea } from "@/components/ui/scroll-area";
import { Skeleton } from "@/components/ui/skeleton";
import { Button } from "@/components/ui/button";
import { SessionItem } from "@/components/SessionItem";
import type { SessionListItemDto } from "@/types";

interface SessionListProps {
  sessions: SessionListItemDto[];
  loading: boolean;
  hasMore: boolean;
  onLoadMore: () => void;
  activeSessionId?: number;
  onSelect: (id: number) => void;
  onRename: (id: number, title: string) => void;
  onDelete: (id: number) => void;
}

export function SessionList({
  sessions,
  loading,
  hasMore,
  onLoadMore,
  activeSessionId,
  onSelect,
  onRename,
  onDelete,
}: SessionListProps) {
  if (loading) {
    return (
      <div className="flex flex-col gap-1.5 px-1">
        {Array.from({ length: 4 }).map((_, i) => (
          <Skeleton key={i} className="h-8 w-full" />
        ))}
      </div>
    );
  }

  return (
    <ScrollArea className="h-full">
      <div className="flex flex-col gap-0.5 px-1">
        {sessions.map((session) => (
          <SessionItem
            key={session.id}
            session={session}
            isActive={session.id === activeSessionId}
            onSelect={() => onSelect(session.id)}
            onRename={(title) => onRename(session.id, title)}
            onDelete={() => onDelete(session.id)}
          />
        ))}
        {hasMore && (
          <Button variant="ghost" size="sm" className="mt-1" onClick={onLoadMore}>
            Load more
          </Button>
        )}
      </div>
    </ScrollArea>
  );
}
