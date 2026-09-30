import { useOutletContext, useParams } from "react-router";
import { Button } from "@/components/ui/button";
import { MessageList } from "@/components/MessageList";
import { MessageInput } from "@/components/MessageInput";
import { useMessages } from "@/hooks/useMessages";
import type { RootOutletContext } from "@/layouts/RootLayout";

export function ChatPage() {
  const { sessionId } = useParams();
  const { onReplyCompleted } = useOutletContext<RootOutletContext>();
  const id = sessionId ? Number(sessionId) : undefined;
  const { messages, loading, sending, sendMessage, failedContent, retryLastMessage } = useMessages(id, onReplyCompleted);

  return (
    <div className="flex h-full flex-col">
      <div className="min-h-0 flex-1">
        <MessageList messages={messages} loading={loading} />
      </div>
      {failedContent && (
        <div className="flex items-center justify-between gap-2 border-t bg-destructive/10 px-3 py-2 text-sm text-destructive">
          <span>Message failed to send.</span>
          <Button variant="destructive" size="xs" onClick={retryLastMessage}>
            Retry
          </Button>
        </div>
      )}
      {id !== undefined && <MessageInput disabled={sending} onSend={sendMessage} />}
    </div>
  );
}
