import { Injectable } from '@angular/core';
import { API_BASE, readErrorText } from './api-error';
import { parseChatEvents } from './chat-events';
import type { ChatEvent, ChatMode } from './models';

export interface ChatStreamHandlers {
  onToken: (token: string) => void;
  onProgress: (checked: number, total: number) => void;
  onDone: (event: ChatEvent) => void;
}

/**
 * Posts a question and reads the SSE reply. Uses `fetch` directly because the reply is a streamed
 * POST body, which `EventSource` cannot send and `HttpClient` would only hand over as one blob.
 */
@Injectable({ providedIn: 'root' })
export class ChatStream {
  async streamAnswer(
    sessionId: number,
    content: string,
    mode: ChatMode,
    handlers: ChatStreamHandlers,
    signal: AbortSignal,
  ): Promise<void> {
    const response = await fetch(`${API_BASE}/sessions/${sessionId}/messages`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ content, mode }),
      signal,
    });
    if (!response.ok || !response.body)
      throw new Error(readErrorText(await response.text()) || response.statusText);

    const reader = response.body.pipeThrough(new TextDecoderStream()).getReader();
    let buffer = '';
    let finished = false;
    try {
      while (true) {
        const { done, value } = await reader.read();
        if (done) break;

        const parsed = parseChatEvents(buffer + value);
        buffer = parsed.rest;
        for (const event of parsed.events) {
          switch (event.type) {
            case 'token':
              if (event.content !== undefined) handlers.onToken(event.content);
              break;
            case 'progress':
              handlers.onProgress(event.checked ?? 0, event.total ?? 0);
              break;
            case 'done':
              finished = true;
              handlers.onDone(event);
              break;
            case 'error':
              throw new Error(event.message ?? 'The reply failed. Send the question again.');
          }
        }
      }
    } finally {
      // Releases the connection when we stop early (error event, handler failure); a no-op once drained.
      void reader.cancel().catch(() => {});
    }

    // The server saves a turn only when it sends `done`; without it the reply is incomplete and unsaved.
    if (!finished) throw new Error('The connection closed before the reply finished.');
  }
}
