import { useCallback, useEffect, useRef, useState } from "react";
import { toast } from "sonner";
import { messageService } from "@/services/messageService";
import { MessageRole, type MessageDto } from "@/types";

export function useMessages(sessionId: number | undefined, onReplyCompleted: (sessionId: number) => void) {
  const [messages, setMessages] = useState<MessageDto[]>([]);
  const [loading, setLoading] = useState(false);
  const [sending, setSending] = useState(false);
  const [failedContent, setFailedContent] = useState<string | null>(null);
  const nextLocalId = useRef(-1);

  useEffect(() => {
    setFailedContent(null);
    if (!sessionId) {
      setMessages([]);
      return;
    }
    setLoading(true);
    messageService
      .list(sessionId)
      .then(setMessages)
      .catch((err) => toast.error(err instanceof Error ? err.message : "Failed to load messages"))
      .finally(() => setLoading(false));
  }, [sessionId]);

  const sendMessage = useCallback(
    async (content: string) => {
      if (!sessionId) return;
      setFailedContent(null);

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
      setMessages((prev) => [...prev, userMessage, assistantMessage]);
      setSending(true);

      try {
        await messageService.send(
          sessionId,
          content,
          (token) =>
            setMessages((prev) => [
              ...prev.slice(0, -1),
              { ...prev.at(-1)!, content: prev.at(-1)!.content + token },
            ]),
          (done) =>
            setMessages((prev) => [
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
        onReplyCompleted(sessionId);
      } catch (err) {
        console.error("Failed to send message:", err);
        toast.error(err instanceof Error ? err.message : "Failed to send message");
        setMessages((prev) => prev.slice(0, -2));
        setFailedContent(content);
      } finally {
        setSending(false);
      }
    },
    [sessionId, onReplyCompleted],
  );

  function retryLastMessage() {
    if (failedContent) sendMessage(failedContent);
  }

  return { messages, loading, sending, sendMessage, failedContent, retryLastMessage };
}
