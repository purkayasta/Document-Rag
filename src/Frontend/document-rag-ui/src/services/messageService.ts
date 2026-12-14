import { http, extractErrorMessage } from "@/services/http";
import { parseChatEvents, type ChatEvent, type ChatMode } from "@/services/ChatEvent";
import type { MessageDto } from "@/types";

export const messageService = {
  list: (sessionId: number): Promise<MessageDto[]> => http(`/sessions/${sessionId}/messages`),

  async send(
    sessionId: number,
    content: string,
    mode: ChatMode,
    handlers: {
      onToken: (token: string) => void;
      onProgress: (checked: number, total: number) => void;
      onDone: (event: ChatEvent) => void;
    },
    signal?: AbortSignal,
  ): Promise<void> {
    const response = await fetch(`/api/sessions/${sessionId}/messages`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ content, mode }),
      signal,
    });
    if (!response.ok || !response.body) throw new Error(await extractErrorMessage(response));

    const reader = response.body.getReader();
    const decoder = new TextDecoder();
    let buffer = "";

    while (true) {
      const { done, value } = await reader.read();
      if (done) break;

      buffer += decoder.decode(value, { stream: true });
      const { events, rest } = parseChatEvents(buffer);
      buffer = rest;

      for (const event of events) {
        if (event.type === "token" && event.content !== undefined) handlers.onToken(event.content);
        if (event.type === "progress") handlers.onProgress(event.checked ?? 0, event.total ?? 0);
        if (event.type === "done") handlers.onDone(event);
        if (event.type === "error") throw new Error(event.message ?? "Failed to send message");
      }
    }
  },
};
