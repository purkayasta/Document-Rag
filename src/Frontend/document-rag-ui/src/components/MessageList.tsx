import { useEffect, useRef, useState } from "react";
import { ArrowDown } from "lucide-react";
import { ScrollArea } from "@/components/ui/scroll-area";
import { Skeleton } from "@/components/ui/skeleton";
import { Button } from "@/components/ui/button";
import { MessageBubble } from "@/components/MessageBubble";
import type { MessageDto } from "@/types";

interface MessageListProps {
  messages: MessageDto[];
  loading: boolean;
}

const NEAR_BOTTOM_THRESHOLD_PX = 80;

export function MessageList({ messages, loading }: MessageListProps) {
  const viewportRef = useRef<HTMLDivElement>(null);
  const bottomRef = useRef<HTMLDivElement>(null);
  const [isNearBottom, setIsNearBottom] = useState(true);

  useEffect(() => {
    if (isNearBottom) bottomRef.current?.scrollIntoView({ behavior: "smooth" });
  }, [messages, isNearBottom]);

  useEffect(() => {
    if (loading) setIsNearBottom(true);
  }, [loading]);

  function handleScroll() {
    const el = viewportRef.current;
    if (!el) return;
    setIsNearBottom(el.scrollHeight - el.scrollTop - el.clientHeight < NEAR_BOTTOM_THRESHOLD_PX);
  }

  function jumpToLatest() {
    bottomRef.current?.scrollIntoView({ behavior: "smooth" });
    setIsNearBottom(true);
  }

  if (loading) {
    return (
      <div className="flex flex-col gap-3 p-4">
        <Skeleton className="h-12 w-2/3" />
        <Skeleton className="ml-auto h-12 w-1/2" />
      </div>
    );
  }

  if (messages.length === 0) {
    return (
      <div className="flex h-full items-center justify-center text-sm text-muted-foreground">
        Select or start a new conversation
      </div>
    );
  }

  return (
    <div className="relative h-full">
      <ScrollArea className="h-full" viewportRef={viewportRef} onViewportScroll={handleScroll}>
        <div className="flex flex-col gap-3 p-4">
          {messages.map((message) => (
            <MessageBubble key={message.id} message={message} />
          ))}
          <div ref={bottomRef} />
        </div>
      </ScrollArea>
      {!isNearBottom && (
        <Button
          variant="secondary"
          size="sm"
          className="absolute bottom-4 left-1/2 -translate-x-1/2 gap-1 shadow-md"
          onClick={jumpToLatest}
        >
          <ArrowDown /> Jump to latest
        </Button>
      )}
    </div>
  );
}
