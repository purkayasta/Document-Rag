import { useCallback, useEffect, useState } from "react";
import { toast } from "sonner";
import { sessionService } from "@/services/sessionService";
import type { SessionListItemDto } from "@/types";

export function useSessions() {
  const [sessions, setSessions] = useState<SessionListItemDto[]>([]);
  const [page, setPage] = useState(1);
  const [totalPages, setTotalPages] = useState(1);
  const [loading, setLoading] = useState(true);

  const refresh = useCallback(async () => {
    try {
      const result = await sessionService.list(1);
      setSessions(result.items);
      setPage(result.page);
      setTotalPages(result.totalPages);
    } catch (err) {
      toast.error(err instanceof Error ? err.message : "Failed to load sessions");
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    refresh();
  }, [refresh]);

  async function loadMore() {
    if (page >= totalPages) return;
    try {
      const result = await sessionService.list(page + 1);
      setSessions((prev) => [...prev, ...result.items]);
      setPage(result.page);
      setTotalPages(result.totalPages);
    } catch (err) {
      toast.error(err instanceof Error ? err.message : "Failed to load more sessions");
    }
  }

  async function createSession(): Promise<number | null> {
    try {
      const created = await sessionService.create();
      await refresh();
      return created.id;
    } catch (err) {
      toast.error(err instanceof Error ? err.message : "Failed to create session");
      return null;
    }
  }

  async function renameSession(id: number, title: string) {
    try {
      await sessionService.rename(id, title);
      await refresh();
    } catch (err) {
      toast.error(err instanceof Error ? err.message : "Failed to rename session");
    }
  }

  async function generateTitle(id: number) {
    const title = sessions.find((s) => s.id === id)?.title;
    if (title === undefined || title.startsWith("New Conversation")) {
      try {
        await sessionService.generateTitle(id);
      } catch (err) {
        console.error("Failed to generate session title:", err);
      }
    }
    await refresh();
  }

  async function deleteSession(id: number) {
    try {
      await sessionService.remove(id);
      await refresh();
    } catch (err) {
      toast.error(err instanceof Error ? err.message : "Failed to delete session");
    }
  }

  return {
    sessions,
    loading,
    hasMore: page < totalPages,
    loadMore,
    createSession,
    renameSession,
    generateTitle,
    deleteSession,
  };
}
