import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  afterRenderEffect,
  input,
  output,
  signal,
  viewChild,
} from '@angular/core';
import { FormField, form, maxLength, required } from '@angular/forms/signals';
import { RouterLink } from '@angular/router';
import type { SessionListItem } from '../core/models';
import { Icon } from '../shared/icon';

@Component({
  selector: 'app-session-item',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink, FormField, Icon],
  template: `
    @if (renaming()) {
      <form class="rename" (submit)="commitRename($event)">
        <input
          #titleInput
          [formField]="renameForm.title"
          aria-label="Conversation title"
          (blur)="commitRename()"
          (keydown.escape)="cancelRename(); $event.stopPropagation()"
        />
      </form>
    } @else {
      <a
        class="link"
        [routerLink]="['/chat', session().id]"
        [class.active]="active()"
        [attr.aria-current]="active() ? 'page' : null"
        [title]="session().title"
        (click)="selected.emit()"
      >
        {{ session().title }}
      </a>
      <div class="actions">
        <button
          type="button"
          class="icon-btn"
          aria-label="Rename conversation"
          (click)="startRename()"
        >
          <app-icon name="pencil" [size]="15" />
        </button>
        <button
          type="button"
          class="icon-btn"
          aria-label="Delete conversation"
          (click)="deleteRequested.emit()"
        >
          <app-icon name="trash" [size]="15" />
        </button>
      </div>
    }
  `,
  styles: `
    :host {
      position: relative;
      display: block;
    }
    .link {
      display: block;
      padding: 0.45rem 4.2rem 0.45rem 0.7rem;
      border-radius: 8px;
      color: var(--muted);
      text-decoration: none;
      font-size: 0.875rem;
      white-space: nowrap;
      overflow: hidden;
      text-overflow: ellipsis;
      &:hover {
        background: var(--sunken);
        color: var(--ink);
      }
      &.active {
        background: var(--accent-soft);
        color: var(--ink);
        font-weight: 500;
      }
    }
    .actions {
      position: absolute;
      right: 0.25rem;
      top: 50%;
      transform: translateY(-50%);
      display: flex;
      opacity: 0;
      transition: opacity 0.1s;
      .icon-btn {
        width: 1.75rem;
        height: 1.75rem;
      }
    }
    :host:hover .actions,
    :host:focus-within .actions {
      opacity: 1;
    }
    @media (hover: none) {
      .actions {
        opacity: 1;
      }
    }
    .rename input {
      width: 100%;
      height: 2rem;
      padding: 0 0.6rem;
      border-radius: 8px;
      border: 1px solid var(--accent);
      background: var(--surface);
      font-size: 0.875rem;
      outline: none;
    }
  `,
})
export class SessionItem {
  readonly session = input.required<SessionListItem>();
  readonly active = input(false);
  readonly selected = output<void>();
  readonly renamed = output<string>();
  readonly deleteRequested = output<void>();

  protected readonly renaming = signal(false);
  private readonly renameModel = signal({ title: '' });
  protected readonly renameForm = form(this.renameModel, (path) => {
    required(path.title);
    maxLength(path.title, 200);
  });
  private readonly titleInput = viewChild<ElementRef<HTMLInputElement>>('titleInput');

  constructor() {
    // focus() first: select() alone doesn't focus in every browser (Safari), and blur/Enter/Escape need focus.
    afterRenderEffect(() => {
      const el = this.titleInput()?.nativeElement;
      el?.focus();
      el?.select();
    });
  }

  protected startRename(): void {
    this.renameModel.set({ title: this.session().title });
    this.renaming.set(true);
  }

  protected cancelRename(): void {
    this.renaming.set(false);
  }

  protected commitRename(event?: Event): void {
    event?.preventDefault();
    if (!this.renaming()) return;
    this.renaming.set(false);
    const title = this.renameModel().title.trim();
    if (this.renameForm().valid() && title !== '' && title !== this.session().title)
      this.renamed.emit(title);
  }
}
