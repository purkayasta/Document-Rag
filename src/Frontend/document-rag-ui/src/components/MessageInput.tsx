import { useState } from "react";
import { Send } from "lucide-react";
import { Button } from "@/components/ui/button";
import { Textarea } from "@/components/ui/textarea";

interface MessageInputProps {
  disabled: boolean;
  onSend: (content: string) => void;
}

export function MessageInput({ disabled, onSend }: MessageInputProps) {
  const [value, setValue] = useState("");

  function submit() {
    const content = value.trim();
    if (!content || disabled) return;
    onSend(content);
    setValue("");
  }

  return (
    <div className="flex flex-col gap-1 border-t p-3">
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
