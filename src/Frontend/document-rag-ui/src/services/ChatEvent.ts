import type { CitationDto } from "@/types";

export type ChatMode = "search" | "scan";

export interface ChatEvent {
  type: "token" | "progress" | "done" | "error";
  content?: string;
  message?: string;
  checked?: number;
  total?: number;
  messageId?: number;
  noContext?: boolean;
  promptTokens?: number | null;
  completionTokens?: number | null;
  searchTokens?: number | null;
  citations?: CitationDto[];
}

/** Splits buffered SSE text into complete events; `rest` is the unfinished tail to prepend to the next read. */
export function parseChatEvents(buffer: string): { events: ChatEvent[]; rest: string } {
  const frames = buffer.split("\n\n");
  const rest = frames.pop() ?? "";
  const events: ChatEvent[] = [];
  for (const frame of frames) {
    if (!frame.startsWith("data: ")) continue;
    try {
      events.push(JSON.parse(frame.slice(6)) as ChatEvent);
    } catch {
      // Skip a malformed frame rather than aborting the whole stream.
    }
  }
  return { events, rest };
}

// Mirrors PromptBuilder.NoContextAnswer: the backend persists this reply but streams no token for it.
const noContextAnswer = "I couldn't find relevant information in the uploaded documents to answer that question.";
const emptyAnswer = "The model returned an empty response.";

/** The text an assistant bubble should end with: what streamed in, or a fallback so it never stays blank. */
export function getFinalAnswerContent(streamed: string, done: ChatEvent): string {
  if (streamed !== "") return streamed;
  return done.noContext ? noContextAnswer : emptyAnswer;
}
