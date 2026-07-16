import { useParams } from "react-router";
import { MessageList } from "@/components/MessageList";
import { MessageInput } from "@/components/MessageInput";
import { useMessages } from "@/hooks/useMessages";

export function ChatPage() {
  const { sessionId } = useParams();
  const id = sessionId ? Number(sessionId) : undefined;
  const { messages, loading, sending, sendMessage } = useMessages(id);

  return (
    <div className="flex h-full flex-col">
      <div className="min-h-0 flex-1">
        <MessageList messages={messages} loading={loading} />
      </div>
      {id !== undefined && <MessageInput disabled={sending} onSend={sendMessage} />}
    </div>
  );
}
