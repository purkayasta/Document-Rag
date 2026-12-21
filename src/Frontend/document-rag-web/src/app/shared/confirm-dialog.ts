import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  effect,
  input,
  model,
  output,
  viewChild,
} from '@angular/core';

/** A modal confirmation on the native <dialog> element (focus trap, Escape and backdrop come for free). */
@Component({
  selector: 'app-confirm-dialog',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <!-- Escape is handled by <dialog> itself; stopping it here keeps it from also closing the mobile drawer. -->
    <dialog
      #dialog
      class="dialog"
      (close)="open.set(false)"
      (click)="onBackdropClick($event)"
      (keydown.escape)="$event.stopPropagation()"
    >
      <!-- Padding lives on this wrapper so only clicks outside the box hit the <dialog> itself. -->
      <div class="body">
        <h2>{{ heading() }}</h2>
        <p>{{ body() }}</p>
        <div class="actions">
          <button type="button" class="btn ghost" (click)="open.set(false)">Cancel</button>
          <button type="button" class="btn danger" (click)="confirmed.emit(); open.set(false)">
            {{ confirmLabel() }}
          </button>
        </div>
      </div>
    </dialog>
  `,
  styles: `
    .dialog {
      width: min(26rem, calc(100vw - 2rem));
      padding: 0;
      border: 1px solid var(--rule);
      border-radius: 14px;
      background: var(--surface-raised);
      color: var(--ink);
      box-shadow: var(--shadow-pop);
      &::backdrop {
        background: rgb(10 14 20 / 0.45);
      }
      &[open] {
        animation: dialog-in 0.16s ease-out;
      }
    }
    .body {
      padding: 1.4rem 1.4rem 1.1rem;
    }
    h2 {
      margin: 0 0 0.4rem;
      font-size: 1.05rem;
      font-weight: 600;
    }
    p {
      margin: 0 0 1.2rem;
      color: var(--muted);
      font-size: 0.9rem;
      line-height: 1.5;
      overflow-wrap: anywhere;
    }
    .actions {
      display: flex;
      justify-content: flex-end;
      gap: 0.5rem;
    }
    @keyframes dialog-in {
      from {
        opacity: 0;
        transform: scale(0.97);
      }
    }
  `,
})
export class ConfirmDialog {
  readonly open = model(false);
  readonly heading = input.required<string>();
  readonly body = input.required<string>();
  readonly confirmLabel = input('Delete');
  readonly confirmed = output<void>();

  private readonly dialog = viewChild.required<ElementRef<HTMLDialogElement>>('dialog');

  constructor() {
    effect(() => {
      const el = this.dialog().nativeElement;
      if (this.open() && !el.open) el.showModal();
      if (!this.open() && el.open) el.close();
    });
  }

  protected onBackdropClick(event: MouseEvent): void {
    if (event.target === this.dialog().nativeElement) this.open.set(false);
  }
}
