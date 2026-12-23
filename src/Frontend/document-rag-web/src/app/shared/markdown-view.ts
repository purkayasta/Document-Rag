import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { renderMarkdown } from './markdown';

/** Renders assistant markdown. The HTML is built from escaped text and still passes Angular's sanitizer. */
@Component({
  selector: 'app-markdown',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'prose', '[innerHTML]': 'html()' },
  template: '',
})
export class MarkdownView {
  readonly content = input.required<string>();
  protected readonly html = computed(() => renderMarkdown(this.content()));
}
