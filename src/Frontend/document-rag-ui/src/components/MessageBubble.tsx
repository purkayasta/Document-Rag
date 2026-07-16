import ReactMarkdown from "react-markdown";
import { Card } from "@/components/ui/card";
import { cn } from "@/lib/utils";
import { MessageRole, type MessageDto } from "@/types";

interface MessageBubbleProps {
  message: MessageDto;
}

export function MessageBubble({ message }: MessageBubbleProps) {
  const isUser = message.role === MessageRole.User;

  return (
    <div className={cn("flex", isUser ? "justify-end" : "justify-start")}>
      <Card
        className={cn(
          "max-w-[85%] px-3 py-2 sm:max-w-[70%]",
          isUser ? "bg-primary text-primary-foreground" : "bg-muted text-foreground",
        )}
      >
        {isUser ? (
          <p className="whitespace-pre-wrap text-sm">{message.content}</p>
        ) : (
          <div className="text-sm [&_code]:rounded [&_code]:bg-background/50 [&_code]:px-1 [&_p]:mb-2 [&_p:last-child]:mb-0 [&_ul]:list-disc [&_ul]:pl-5 [&_ol]:list-decimal [&_ol]:pl-5">
            <ReactMarkdown>{message.content}</ReactMarkdown>
          </div>
        )}
      </Card>
    </div>
  );
}
