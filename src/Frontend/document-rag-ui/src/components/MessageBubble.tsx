import { lazy, Suspense } from "react";
import { FileText } from "lucide-react";
import { Card } from "@/components/ui/card";
import { Badge } from "@/components/ui/badge";
import { cn } from "@/lib/utils";
import { MessageRole, type MessageDto } from "@/types";

const MarkdownContent = lazy(() => import("@/components/MarkdownContent"));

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
          <div className="text-sm">
            <Suspense fallback={<p className="whitespace-pre-wrap">{message.content}</p>}>
              <MarkdownContent content={message.content} />
            </Suspense>
            {message.citations != null && message.citations.length > 0 && (
              <div className="mt-2 flex flex-wrap items-center gap-1.5">
                <span className="text-[11px] text-muted-foreground">Sources:</span>
                {message.citations.map((citation, index) => (
                  <Badge key={`${citation.documentId ?? index}-${citation.fileName}`} variant="outline" className="gap-1 text-[11px]">
                    <FileText />
                    {citation.fileName} · {Math.round(citation.relevance * 100)}%
                    {citation.documentId === null && <span className="text-muted-foreground">(no longer available)</span>}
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
