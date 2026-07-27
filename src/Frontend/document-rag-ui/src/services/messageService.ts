import { http, extractErrorMessage } from "@/services/http";
import type { CitationDto, MessageDto } from "@/types";

export interface ChatEvent {
  type: "token" | "done" | "error";
  content?: string;
  message?: string;
  messageId?: number;
  noContext?: boolean;
  promptTokens?: number | null;
  completionTokens?: number | null;
  searchTokens?: number | null;
  citations?: CitationDto[];
}

export const messageService = {
  list: (sessionId: number): Promise<MessageDto[]> => http(`/sessions/${sessionId}/messages`),

  async send(
    sessionId: number,
    content: string,
    onToken: (token: string) => void,
    onDone: (event: ChatEvent) => void,
  ): Promise<void> {
    const response = await fetch(`/api/sessions/${sessionId}/messages`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ content }),
    });
    if (!response.ok || !response.body) throw new Error(await extractErrorMessage(response));

    const reader = response.body.getReader();
    const decoder = new TextDecoder();
    let buffer = "";

    while (true) {
      const { done, value } = await reader.read();
      if (done) break;

      buffer += decoder.decode(value, { stream: true });
      const lines = buffer.split("\n\n");
      buffer = lines.pop() ?? "";

      for (const line of lines) {
        if (!line.startsWith("data: ")) continue;
        const event = JSON.parse(line.slice(6)) as ChatEvent;
        if (event.type === "token" && event.content !== undefined) onToken(event.content);
        if (event.type === "done") onDone(event);
        if (event.type === "error") throw new Error(event.message ?? "Failed to send message");
      }
    }
  },
};
