import { useCallback, useEffect, useState } from "react";
import { toast } from "sonner";
import { sessionService } from "@/services/sessionService";
import type { SessionListItemDto } from "@/types";

export function useSessions() {
  const [sessions, setSessions] = useState<SessionListItemDto[]>([]);
  const [loading, setLoading] = useState(true);

  const refresh = useCallback(async () => {
    try {
      setSessions(await sessionService.list());
    } catch (err) {
      toast.error(err instanceof Error ? err.message : "Failed to load sessions");
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    refresh();
  }, [refresh]);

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

  async function deleteSession(id: number) {
    try {
      await sessionService.remove(id);
      await refresh();
    } catch (err) {
      toast.error(err instanceof Error ? err.message : "Failed to delete session");
    }
  }

  return { sessions, loading, createSession, renameSession, deleteSession };
}
