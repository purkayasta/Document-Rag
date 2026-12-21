import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { ToastService } from '../core/toast';
import { Icon } from './icon';

@Component({
  selector: 'app-toast-outlet',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Icon],
  template: `
    <ol class="toasts" aria-live="polite">
      @for (toast of toasts.toasts(); track toast.id) {
        <li
          class="toast"
          [class.error]="toast.kind === 'error'"
          [attr.role]="toast.kind === 'error' ? 'alert' : 'status'"
        >
          <app-icon [name]="toast.kind === 'error' ? 'alert' : 'check'" [size]="16" />
          <span>{{ toast.text }}</span>
          <button
            type="button"
            class="icon-btn"
            aria-label="Dismiss"
            (click)="toasts.dismiss(toast.id)"
          >
            <app-icon name="close" [size]="14" />
          </button>
        </li>
      }
    </ol>
  `,
  styles: `
    .toasts {
      position: fixed;
      right: 1rem;
      bottom: 1rem;
      z-index: 50;
      display: flex;
      flex-direction: column;
      gap: 0.5rem;
      margin: 0;
      padding: 0;
      list-style: none;
      max-width: min(24rem, calc(100vw - 2rem));
    }
    .toast {
      display: flex;
      align-items: flex-start;
      gap: 0.6rem;
      padding: 0.7rem 0.6rem 0.7rem 0.85rem;
      border-radius: 10px;
      background: var(--surface-raised);
      color: var(--ink);
      border: 1px solid var(--rule);
      box-shadow: var(--shadow-pop);
      font-size: 0.875rem;
      line-height: 1.4;
      animation: toast-in 0.18s ease-out;
      app-icon {
        margin-top: 0.1rem;
        color: var(--accent);
      }
      span {
        flex: 1;
      }
      &.error app-icon {
        color: var(--danger);
      }
      &.error {
        border-color: color-mix(in srgb, var(--danger) 35%, var(--rule));
      }
    }
    @keyframes toast-in {
      from {
        opacity: 0;
        transform: translateY(6px);
      }
    }
  `,
})
export class ToastOutlet {
  protected readonly toasts = inject(ToastService);
}
