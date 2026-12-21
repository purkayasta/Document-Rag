import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  afterNextRender,
  afterRenderEffect,
  computed,
  input,
  output,
  signal,
  viewChild,
} from '@angular/core';
import { FormField, form, required } from '@angular/forms/signals';
import type { ChatMode } from '../core/models';
import { Icon } from '../shared/icon';

export interface ComposedMessage {
  content: string;
  mode: ChatMode;
}

/** Browsers without `field-sizing` (Firefox) get the textarea grown by script instead. */
const GROWS_NATIVELY = typeof CSS !== 'undefined' && CSS.supports('field-sizing', 'content');

@Component({
  selector: 'app-composer',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormField, Icon],
  templateUrl: './composer.html',
  styleUrl: './composer.scss',
})
export class Composer {
  /** A reply is being written here: the send button becomes Stop. */
  readonly busy = input(false);
  /** Sending isn't possible right now (a reply is being written in another conversation). */
  readonly blockedReason = input<string | null>(null);
  readonly placeholder = input('Ask about your documents');
  readonly send = output<ComposedMessage>();
  readonly stop = output<void>();

  protected readonly mode = signal<ChatMode>('search');
  private readonly model = signal({ content: '' });
  protected readonly composer = form(this.model, (path) => required(path.content));
  protected readonly canSend = computed(
    () => !this.busy() && this.blockedReason() === null && this.model().content.trim() !== '',
  );

  private readonly textarea = viewChild.required<ElementRef<HTMLTextAreaElement>>('textarea');

  constructor() {
    afterNextRender(() => this.textarea().nativeElement.focus());
    if (!GROWS_NATIVELY) {
      afterRenderEffect(() => {
        this.model();
        const el = this.textarea().nativeElement;
        el.style.height = 'auto';
        el.style.height = `${el.scrollHeight}px`;
      });
    }
  }

  /** Puts text back after a send the parent couldn't carry out, so nothing typed is lost. */
  restoreDraft(content: string): void {
    this.model.set({ content });
  }

  protected onKeydown(event: KeyboardEvent): void {
    if (event.key === 'Enter' && !event.shiftKey && !event.isComposing) {
      event.preventDefault();
      this.submit();
    }
  }

  protected submit(event?: Event): void {
    event?.preventDefault();
    if (!this.canSend()) return;
    this.send.emit({ content: this.model().content.trim(), mode: this.mode() });
    this.model.set({ content: '' });
    this.composer().reset();
  }
}
