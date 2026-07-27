import ReactMarkdown from "react-markdown";
import { FileText } from "lucide-react";
import { Card } from "@/components/ui/card";
import { Badge } from "@/components/ui/badge";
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
        ) : message.content === "" ? (
          <div className="flex gap-1 py-1" aria-label="Assistant is typing">
            <span className="typing-dot" />
            <span className="typing-dot" />
            <span className="typing-dot" />
          </div>
        ) : (
          <div className="text-sm [&_code]:rounded [&_code]:bg-background/50 [&_code]:px-1 [&_p]:mb-2 [&_p:last-child]:mb-0 [&_ul]:list-disc [&_ul]:pl-5 [&_ol]:list-decimal [&_ol]:pl-5">
            <ReactMarkdown>{message.content}</ReactMarkdown>
            {message.citations != null && message.citations.length > 0 && (
              <div className="mt-2 flex flex-wrap items-center gap-1.5">
                <span className="text-[11px] text-muted-foreground">Sources:</span>
                {message.citations.map((citation) => (
                  <Badge key={`${citation.documentId}-${citation.fileName}`} variant="outline" className="gap-1 text-[11px]">
                    <FileText />
                    {citation.fileName} · {Math.round(citation.relevance * 100)}%
                  </Badge>
                ))}
              </div>
            )}
            {message.completionTokens != null && (
              <p className="mt-1.5 text-[11px] text-muted-foreground">
                {(message.searchTokens ?? 0) + (message.promptTokens ?? 0) + (message.completionTokens ?? 0)} tokens
                used
              </p>
            )}
          </div>
        )}
      </Card>
    </div>
  );
}
