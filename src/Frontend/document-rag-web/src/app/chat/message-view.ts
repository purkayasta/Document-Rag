import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { DecimalPipe } from '@angular/common';
import { MessageRole, type Message } from '../core/models';
import { Icon } from '../shared/icon';
import { MarkdownView } from '../shared/markdown-view';

@Component({
  selector: 'app-message',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [MarkdownView, Icon, DecimalPipe],
  templateUrl: './message-view.html',
  styleUrl: './message-view.scss',
  host: { '[class.user]': 'isUser()', '[class.assistant]': '!isUser()' },
})
export class MessageView {
  readonly message = input.required<Message>();

  protected readonly isUser = computed(() => this.message().role === MessageRole.User);
  protected readonly citations = computed(() => this.message().citations ?? []);
  protected readonly totalTokens = computed(() => {
    const m = this.message();
    if (m.completionTokens == null) return null;
    return (m.searchTokens ?? 0) + (m.promptTokens ?? 0) + m.completionTokens;
  });
}
