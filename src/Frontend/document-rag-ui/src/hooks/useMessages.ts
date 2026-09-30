import { useEffect, useRef, useState } from "react";
import { toast } from "sonner";
import { messageService } from "@/services/messageService";
import { MessageRole, type MessageDto } from "@/types";

// State is tagged with the session it belongs to. Everything the hook returns is derived for the
// *current* session, so switching sessions never shows another session's messages, and late
// responses or still-streaming replies from a previous session can't leak into the new one.
interface SessionMessages {
  sessionId: number;
  messages: MessageDto[];
}

interface FailedSend {
  sessionId: number;
  content: string;
}

const noMessages: MessageDto[] = [];

export function useMessages(sessionId: number | undefined, onReplyCompleted: (sessionId: number) => void) {
  const [loaded, setLoaded] = useState<SessionMessages | null>(null);
  const [failedSend, setFailedSend] = useState<FailedSend | null>(null);
  const [sendingSessionId, setSendingSessionId] = useState<number | null>(null);
  const nextLocalId = useRef(-1);

  const messages = loaded !== null && loaded.sessionId === sessionId ? loaded.messages : noMessages;
  const loading = sessionId !== undefined && loaded?.sessionId !== sessionId;
  const sending = sessionId !== undefined && sendingSessionId === sessionId;
  const failedContent = failedSend !== null && failedSend.sessionId === sessionId ? failedSend.content : null;

  useEffect(() => {
    if (sessionId === undefined) return;

    let cancelled = false;
    messageService
      .list(sessionId)
      .then((list) => {
        if (!cancelled) setLoaded({ sessionId, messages: list });
      })
      .catch((err) => {
        if (cancelled) return;
        toast.error(err instanceof Error ? err.message : "Failed to load messages");
        setLoaded({ sessionId, messages: [] });
      });
    return () => {
      cancelled = true;
    };
  }, [sessionId]);

  /** Applies an update to a session's messages; ignored once the user has moved on to another session. */
  function updateSessionMessages(targetSessionId: number, update: (messages: MessageDto[]) => MessageDto[]) {
    setLoaded((prev) =>
      prev?.sessionId === targetSessionId ? { sessionId: targetSessionId, messages: update(prev.messages) } : prev,
    );
  }

  async function sendMessage(content: string) {
    if (sessionId === undefined) return;
    const targetSessionId = sessionId;
    setFailedSend(null);

    const userMessage: MessageDto = {
      id: nextLocalId.current--,
      role: MessageRole.User,
      content,
      createdAt: new Date().toISOString(),
    };
    const assistantMessage: MessageDto = {
      id: nextLocalId.current--,
      role: MessageRole.Assistant,
      content: "",
      createdAt: new Date().toISOString(),
    };
    updateSessionMessages(targetSessionId, (prev) => [...prev, userMessage, assistantMessage]);
    setSendingSessionId(targetSessionId);

    try {
      await messageService.send(
        targetSessionId,
        content,
        (token) =>
          updateSessionMessages(targetSessionId, (prev) => [
            ...prev.slice(0, -1),
            { ...prev.at(-1)!, content: prev.at(-1)!.content + token },
          ]),
        (done) =>
          updateSessionMessages(targetSessionId, (prev) => [
            ...prev.slice(0, -1),
            {
              ...prev.at(-1)!,
              id: done.messageId ?? prev.at(-1)!.id,
              promptTokens: done.promptTokens,
              completionTokens: done.completionTokens,
              searchTokens: done.searchTokens,
              citations: done.citations,
            },
          ]),
      );
      onReplyCompleted(targetSessionId);
    } catch (err) {
      console.error("Failed to send message:", err);
      toast.error(err instanceof Error ? err.message : "Failed to send message");
      updateSessionMessages(targetSessionId, (prev) => prev.slice(0, -2));
      setFailedSend({ sessionId: targetSessionId, content });
    } finally {
      setSendingSessionId((prev) => (prev === targetSessionId ? null : prev));
    }
  }

  function retryLastMessage() {
    if (failedContent) sendMessage(failedContent);
  }

  return { messages, loading, sending, sendMessage, failedContent, retryLastMessage };
}
