export const MessageRole = { User: 0, Assistant: 1 } as const;
export type MessageRole = (typeof MessageRole)[keyof typeof MessageRole];

export interface MessageDto {
  id: number;
  role: MessageRole;
  content: string;
  createdAt: string;
  promptTokens?: number | null;
  completionTokens?: number | null;
}

export interface SessionListItemDto {
  id: number;
  title: string;
  createdAt: string;
  updatedAt: string;
  messageCount: number;
  lastMessage: string | null;
}

export interface CreateSessionDto {
  id: number;
  title: string;
  createdAt: string;
}

export interface RenameSessionDto {
  id: number;
  title: string;
  updatedAt: string;
}

export interface SessionDetailDto {
  id: number;
  title: string;
  createdAt: string;
  updatedAt: string;
  messages: MessageDto[];
}

export interface DocumentDto {
  id: number;
  fileName: string;
  chunkCount: number;
  tags: string[];
  createdAt: string;
  status: "Pending" | "Processing" | "Completed" | "Failed";
}
