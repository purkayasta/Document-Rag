import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  afterRenderEffect,
  computed,
  effect,
  inject,
  input,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import { DecimalPipe } from '@angular/common';
import { Router } from '@angular/router';
import { SessionStore } from '../core/session-store';
import { Icon } from '../shared/icon';
import { ChatStore } from './chat-store';
import { Composer, type ComposedMessage } from './composer';
import { MessageView } from './message-view';
import { WelcomeArt } from './welcome-art';

/** How close to the bottom (px) still counts as "following" the conversation. */
const FOLLOW_THRESHOLD_PX = 120;

@Component({
  selector: 'app-chat-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Composer, MessageView, Icon, DecimalPipe, WelcomeArt],
  templateUrl: './chat-page.html',
  styleUrl: './chat-page.scss',
})
export class ChatPage {
  protected readonly chat = inject(ChatStore);
  private readonly sessions = inject(SessionStore);
  private readonly router = inject(Router);

  /** Bound from the `chat/:sessionId` route parameter (digits only, see app.routes); absent on the new-chat page. */
  readonly sessionId = input<string>();

  private readonly id = computed(() => {
    const raw = this.sessionId();
    return raw === undefined ? null : Number(raw);
  });
  private readonly scroller = viewChild<ElementRef<HTMLElement>>('scroller');
  private readonly composer = viewChild(Composer);
  private destroyed = false;
  protected readonly following = signal(true);
  protected readonly starting = signal(false);
  protected readonly blockedReason = computed(() =>
    this.chat.busyElsewhere() ? 'Another conversation is still getting its reply.' : null,
  );
  protected readonly isEmpty = computed(
    () => !this.chat.loading() && this.chat.messages().length === 0,
  );

  constructor() {
    inject(DestroyRef).onDestroy(() => (this.destroyed = true));

    effect(() => {
      const id = this.id();
      untracked(() => {
        this.following.set(true);
        void this.chat.openSession(id);
      });
    });

    // Keep the newest text in view while the reader is at the bottom; leave them be if they scrolled up.
    afterRenderEffect(() => {
      this.chat.messages();
      const el = this.scroller()?.nativeElement;
      if (el && untracked(this.following)) el.scrollTop = el.scrollHeight;
    });
  }

  protected async onSend(message: ComposedMessage): Promise<void> {
    const existing = this.id();
    if (existing !== null) {
      void this.chat.sendMessage(message.content, message.mode);
      return;
    }

    // First question on the new-chat page: create the conversation, then ask in it.
    this.starting.set(true);
    const created = await this.sessions.createSession();
    this.starting.set(false);
    // The reader moved on while the conversation was being created: don't pull them back.
    if (this.destroyed) return;
    if (created === null) {
      this.composer()?.restoreDraft(message.content);
      return;
    }
    this.chat.startEmptySession(created);
    void this.chat.sendMessage(message.content, message.mode);
    await this.router.navigate(['/chat', created]);
  }

  protected onScroll(): void {
    const el = this.scroller()?.nativeElement;
    if (el)
      this.following.set(el.scrollHeight - el.scrollTop - el.clientHeight < FOLLOW_THRESHOLD_PX);
  }

  protected jumpToLatest(): void {
    const el = this.scroller()?.nativeElement;
    el?.scrollTo({ top: el.scrollHeight, behavior: 'smooth' });
    this.following.set(true);
  }
}
