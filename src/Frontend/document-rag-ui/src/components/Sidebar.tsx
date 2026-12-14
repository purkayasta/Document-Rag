import { Plus } from "lucide-react";
import { Button } from "@/components/ui/button";
import { SessionList } from "@/components/SessionList";
import type { SessionListItemDto } from "@/types";

interface SidebarProps {
  sessions: SessionListItemDto[];
  sessionsLoading: boolean;
  sessionsHasMore: boolean;
  onLoadMoreSessions: () => void;
  activeSessionId?: number;
  onSelectSession: (id: number) => void;
  onNewChat: () => void;
  onRenameSession: (id: number, title: string) => void;
  onDeleteSession: (id: number) => void;
}

export function Sidebar({
  sessions,
  sessionsLoading,
  sessionsHasMore,
  onLoadMoreSessions,
  activeSessionId,
  onSelectSession,
  onNewChat,
  onRenameSession,
  onDeleteSession,
}: SidebarProps) {
  return (
    <div className="flex h-full flex-col gap-2 p-2">
      <Button variant="outline" className="justify-start gap-1.5" onClick={onNewChat}>
        <Plus /> New Chat
      </Button>

      <div className="min-h-0 flex-1">
        <SessionList
          sessions={sessions}
          loading={sessionsLoading}
          hasMore={sessionsHasMore}
          onLoadMore={onLoadMoreSessions}
          activeSessionId={activeSessionId}
          onSelect={onSelectSession}
          onRename={onRenameSession}
          onDelete={onDeleteSession}
        />
      </div>
    </div>
  );
}
