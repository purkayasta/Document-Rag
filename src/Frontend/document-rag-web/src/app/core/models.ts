/** Wire shapes returned by the Document-Rag API (camelCase JSON). */

export const MessageRole = { User: 0, Assistant: 1 } as const;
export type MessageRole = (typeof MessageRole)[keyof typeof MessageRole];

export type ChatMode = 'search' | 'scan';

export interface Citation {
  /** Null once the cited document has been deleted. */
  documentId: number | null;
  fileName: string;
  relevance: number;
}

export interface Message {
  id: number;
  role: MessageRole;
  content: string;
  createdAt: string;
  promptTokens?: number | null;
  completionTokens?: number | null;
  searchTokens?: number | null;
  citations?: Citation[];
}

export interface SessionListItem {
  id: number;
  title: string;
  createdAt: string;
  updatedAt: string;
  messageCount: number;
  lastMessage: string | null;
}

export interface CreatedSession {
  id: number;
  title: string;
  createdAt: string;
}

export interface RenamedSession {
  id: number;
  title: string;
  updatedAt: string;
}

export type DocumentStatus = 'Pending' | 'Processing' | 'Completed' | 'Failed';

export interface DocumentSummary {
  id: number;
  fileName: string;
  chunkCount: number;
  createdAt: string;
  status: DocumentStatus;
  error?: string | null;
}

export interface UploadedDocument {
  id: number;
  fileName: string;
  status: DocumentStatus;
}

export interface IngestionStats {
  total: number;
  succeeded: number;
  failed: number;
  recentFailureRatio: number;
}

export interface Paged<T> {
  items: T[];
  page: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
}

export interface HealthCheck {
  ok: boolean;
  name: string;
}

export interface HealthReport {
  database: HealthCheck;
  embeddingModel: HealthCheck;
  chatModel: HealthCheck;
  enrichmentModel: HealthCheck;
}

/** A piece of a log message: literal text, or a property value when `property` is set. */
export interface LogSegment {
  text: string;
  property?: string | null;
}

/** Application: what the app does for the user. System: health checks, status polling, the log stream, framework logs. */
export type LogGroup = 'Application' | 'System';

export interface LogEntry {
  sequence: number;
  timestamp: string;
  level: string;
  category: string;
  /** The fully rendered message. */
  message: string;
  /** The message split into text and property values, for highlighting. */
  segments: LogSegment[];
  /** Every property of the event as text (raw values), except the category and the group. */
  properties: Record<string, string>;
  group: LogGroup;
  exception?: string | null;
  sessionId?: number | null;
  sessionName?: string | null;
}

/** One server-sent event of a chat reply stream. */
export interface ChatEvent {
  type: 'token' | 'progress' | 'done' | 'error';
  content?: string;
  message?: string;
  checked?: number;
  total?: number;
  messageId?: number;
  noContext?: boolean;
  promptTokens?: number | null;
  completionTokens?: number | null;
  searchTokens?: number | null;
  citations?: Citation[];
}
