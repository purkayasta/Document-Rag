import { useEffect, useRef, useState } from "react";
import { toast } from "sonner";
import { getFinalAnswerContent, type ChatMode } from "@/services/ChatEvent";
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
  mode: ChatMode;
}

interface ScanProgress {
  sessionId: number;
  checked: number;
  total: number;
}

const noMessages: MessageDto[] = [];

export function useMessages(sessionId: number | undefined, onReplyCompleted: (sessionId: number) => void) {
  const [loaded, setLoaded] = useState<SessionMessages | null>(null);
  const [failedSend, setFailedSend] = useState<FailedSend | null>(null);
  const [sendingSessionId, setSendingSessionId] = useState<number | null>(null);
  const [scanProgressState, setScanProgress] = useState<ScanProgress | null>(null);
  const nextLocalId = useRef(-1);
  const abortRef = useRef<AbortController | null>(null);

  const messages = loaded !== null && loaded.sessionId === sessionId ? loaded.messages : noMessages;
  const loading = sessionId !== undefined && loaded?.sessionId !== sessionId;
  const sending = sessionId !== undefined && sendingSessionId === sessionId;
  const failedContent = failedSend !== null && failedSend.sessionId === sessionId ? failedSend.content : null;
  const scanProgress = scanProgressState?.sessionId === sessionId ? scanProgressState : null;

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

  async function sendMessage(content: string, mode: ChatMode = "search") {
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
    const controller = new AbortController();
    abortRef.current = controller;

    try {
      await messageService.send(
        targetSessionId,
        content,
        mode,
        {
          onToken: (token) =>
            updateSessionMessages(targetSessionId, (prev) => [
              ...prev.slice(0, -1),
              { ...prev.at(-1)!, content: prev.at(-1)!.content + token },
            ]),
          onProgress: (checked, total) => setScanProgress({ sessionId: targetSessionId, checked, total }),
          onDone: (done) =>
            updateSessionMessages(targetSessionId, (prev) => [
              ...prev.slice(0, -1),
              {
                ...prev.at(-1)!,
                id: done.messageId ?? prev.at(-1)!.id,
                content: getFinalAnswerContent(prev.at(-1)!.content, done),
                promptTokens: done.promptTokens,
                completionTokens: done.completionTokens,
                searchTokens: done.searchTokens,
                citations: done.citations,
              },
            ]),
        },
        controller.signal,
      );
      onReplyCompleted(targetSessionId);
    } catch (err) {
      if (controller.signal.aborted) {
        updateSessionMessages(targetSessionId, (prev) => prev.slice(0, -2));
        toast.info("Scan cancelled");
        return;
      }
      console.error("Failed to send message:", err);
      toast.error(err instanceof Error ? err.message : "Failed to send message");
      updateSessionMessages(targetSessionId, (prev) => prev.slice(0, -2));
      setFailedSend({ sessionId: targetSessionId, content, mode });
    } finally {
      setSendingSessionId((prev) => (prev === targetSessionId ? null : prev));
      setScanProgress((prev) => (prev?.sessionId === targetSessionId ? null : prev));
      if (abortRef.current === controller) abortRef.current = null;
    }
  }

  function retryLastMessage() {
    if (failedSend !== null && failedSend.sessionId === sessionId) sendMessage(failedSend.content, failedSend.mode);
  }

  function cancelScan() {
    abortRef.current?.abort();
  }

  return { messages, loading, sending, scanProgress, sendMessage, cancelScan, failedContent, retryLastMessage };
}
