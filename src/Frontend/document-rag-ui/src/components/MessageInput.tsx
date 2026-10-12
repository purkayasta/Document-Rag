import { useState } from "react";
import { Send } from "lucide-react";
import { Button } from "@/components/ui/button";
import { Textarea } from "@/components/ui/textarea";
import type { ChatMode } from "@/services/ChatEvent";

interface MessageInputProps {
  disabled: boolean;
  onSend: (content: string, mode: ChatMode) => void;
}

export function MessageInput({ disabled, onSend }: MessageInputProps) {
  const [value, setValue] = useState("");
  const [mode, setMode] = useState<ChatMode>("search");

  function submit() {
    const content = value.trim();
    if (!content || disabled) return;
    onSend(content, mode);
    setValue("");
  }

  return (
    <div className="flex flex-col gap-1 border-t p-3">
      <div className="flex items-center gap-2 text-[11px] text-muted-foreground">
        {(["search", "scan"] as const).map((option) => (
          <Button
            key={option}
            size="xs"
            variant={mode === option ? "default" : "outline"}
            aria-pressed={mode === option}
            onClick={() => setMode(option)}
          >
            {option === "search" ? "Search" : "Scan"}
          </Button>
        ))}
        {mode === "scan" && <span>Scan checks every document, for &quot;how many&quot; / &quot;list all&quot; questions.</span>}
      </div>
      <div className="flex items-end gap-2">
        <Textarea
          value={value}
          onChange={(e) => setValue(e.target.value)}
          onKeyDown={(e) => {
            if (e.key === "Enter" && !e.shiftKey) {
              e.preventDefault();
              submit();
            }
          }}
          placeholder="Ask a question..."
          className="max-h-40"
        />
        <Button size="icon" disabled={disabled || !value.trim()} onClick={submit}>
          <Send />
        </Button>
      </div>
      <p className="text-right text-[11px] text-muted-foreground">
        <kbd className="rounded border px-1 py-0.5">Enter</kbd> to send ·{" "}
        <kbd className="rounded border px-1 py-0.5">Shift + Enter</kbd> for a new line
      </p>
    </div>
  );
}
