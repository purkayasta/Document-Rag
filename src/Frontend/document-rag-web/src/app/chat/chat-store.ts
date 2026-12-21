import { Injectable, computed, inject, signal } from '@angular/core';
import { getErrorMessage } from '../core/api-error';
import { getFinalAnswerContent } from '../core/chat-events';
import { ChatStream } from '../core/chat-stream';
import { MessageRole, type ChatMode, type Message } from '../core/models';
import { SessionApi } from '../core/session-api';
import { SessionStore } from '../core/session-store';
import { ToastService } from '../core/toast';

/** The one reply being written. Only one streams at a time, so stop and progress always have a single owner. */
interface ActiveReply {
  sessionId: number;
  questionId: number;
  replyId: number;
  controller: AbortController;
  progress: { checked: number; total: number } | null;
}

interface FailedSend {
  sessionId: number;
  content: string;
  mode: ChatMode;
}

const NO_MESSAGES: Message[] = [];

@Injectable({ providedIn: 'root' })
export class ChatStore {
  private readonly api = inject(SessionApi);
  private readonly stream = inject(ChatStream);
  private readonly sessions = inject(SessionStore);
  private readonly toast = inject(ToastService);

  private readonly openSessionId = signal<number | null>(null);
  /** Messages per conversation. A reply keeps streaming into its own entry while another conversation is open. */
  private readonly conversations = signal<ReadonlyMap<number, Message[]>>(new Map());
  private readonly active = signal<ActiveReply | null>(null);
  private readonly failedSend = signal<FailedSend | null>(null);
  /** Latest load request per conversation, so an older response can't overwrite a newer one. */
  private readonly loadTokens = new Map<number, number>();
  private nextLoadToken = 1;
  private nextLocalId = -1;

  readonly messages = computed(() => {
    const id = this.openSessionId();
    return (id !== null && this.conversations().get(id)) || NO_MESSAGES;
  });
  readonly loading = computed(() => {
    const id = this.openSessionId();
    return id !== null && !this.conversations().has(id);
  });
  /** A reply is being written in the open conversation. */
  readonly sending = computed(() => {
    const id = this.openSessionId();
    return id !== null && this.active()?.sessionId === id;
  });
  /** A reply is being written in another conversation, so sending here has to wait. */
  readonly busyElsewhere = computed(() => {
    const active = this.active();
    return active !== null && active.sessionId !== this.openSessionId();
  });
  readonly failedContent = computed(() => {
    const failed = this.failedSend();
    return failed !== null && failed.sessionId === this.openSessionId() ? failed.content : null;
  });
  readonly scanProgress = computed(() =>
    this.sending() ? (this.active()?.progress ?? null) : null,
  );

  /** Shows a conversation and refreshes its messages, unless a reply is streaming into it. */
  async openSession(sessionId: number | null): Promise<void> {
    this.openSessionId.set(sessionId);
    if (sessionId === null || this.active()?.sessionId === sessionId) return;

    const token = this.nextLoadToken++;
    this.loadTokens.set(sessionId, token);
    try {
      const messages = await this.api.getMessages(sessionId);
      if (this.isLatestLoad(sessionId, token)) this.setMessages(sessionId, messages);
    } catch (error) {
      if (!this.isLatestLoad(sessionId, token)) return;
      this.toast.error(getErrorMessage(error, 'Messages could not be loaded.'));
      if (!this.conversations().has(sessionId)) this.setMessages(sessionId, []);
    }
  }

  /** Marks a just-created conversation as loaded and empty, so opening it doesn't fetch over the first reply. */
  startEmptySession(sessionId: number): void {
    this.setMessages(sessionId, []);
    this.openSessionId.set(sessionId);
  }

  async sendMessage(content: string, mode: ChatMode): Promise<void> {
    const sessionId = this.openSessionId();
    if (sessionId === null || this.active() !== null) return;
    this.failedSend.set(null);
    // Any load still in flight predates this question and would drop it, so retire it.
    this.loadTokens.delete(sessionId);

    const questionId = this.nextLocalId--;
    const replyId = this.nextLocalId--;
    const now = new Date().toISOString();
    this.updateMessages(sessionId, (list) => [
      ...list,
      { id: questionId, role: MessageRole.User, content, createdAt: now },
      { id: replyId, role: MessageRole.Assistant, content: '', createdAt: now },
    ]);
    const controller = new AbortController();
    this.active.set({ sessionId, questionId, replyId, controller, progress: null });

    try {
      await this.stream.streamAnswer(
        sessionId,
        content,
        mode,
        {
          onToken: (token) =>
            this.updateReply(sessionId, replyId, (reply) => ({
              ...reply,
              content: reply.content + token,
            })),
          onProgress: (checked, total) =>
            this.active.update((a) =>
              a?.replyId === replyId ? { ...a, progress: { checked, total } } : a,
            ),
          onDone: (done) =>
            this.updateReply(sessionId, replyId, (reply) => ({
              ...reply,
              id: done.messageId ?? reply.id,
              content: getFinalAnswerContent(reply.content, done),
              promptTokens: done.promptTokens,
              completionTokens: done.completionTokens,
              searchTokens: done.searchTokens,
              citations: done.citations,
            })),
        },
        controller.signal,
      );
      void this.sessions.refreshAfterReply(sessionId);
    } catch (error) {
      this.updateMessages(sessionId, (list) =>
        list.filter((m) => m.id !== questionId && m.id !== replyId),
      );
      if (controller.signal.aborted) {
        this.toast.info('Stopped. The question was not saved.');
        return;
      }
      this.toast.error(getErrorMessage(error, 'The reply failed.'));
      this.failedSend.set({ sessionId, content, mode });
    } finally {
      this.active.update((a) => (a?.replyId === replyId ? null : a));
    }
  }

  retryFailedMessage(): void {
    const failed = this.failedSend();
    if (failed !== null && failed.sessionId === this.openSessionId())
      void this.sendMessage(failed.content, failed.mode);
  }

  stopReply(): void {
    this.active()?.controller.abort();
  }

  private isLatestLoad(sessionId: number, token: number): boolean {
    return this.loadTokens.get(sessionId) === token;
  }

  private setMessages(sessionId: number, messages: Message[]): void {
    this.conversations.update((map) => new Map(map).set(sessionId, messages));
  }

  private updateMessages(sessionId: number, update: (list: Message[]) => Message[]): void {
    this.conversations.update((map) =>
      new Map(map).set(sessionId, update(map.get(sessionId) ?? [])),
    );
  }

  /** Updates the reply placeholder by its id — never "the last message", which may be something else. */
  private updateReply(
    sessionId: number,
    replyId: number,
    update: (reply: Message) => Message,
  ): void {
    this.updateMessages(sessionId, (list) => list.map((m) => (m.id === replyId ? update(m) : m)));
  }
}
