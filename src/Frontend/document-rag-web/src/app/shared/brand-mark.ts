import { ChangeDetectionStrategy, Component } from '@angular/core';

/**
 * The app's mark — a page with one highlighted passage (the same drawing as the README banner and
 * `public/favicon.svg`). Inline so it follows the app's theme variables.
 */
@Component({
  selector: 'app-brand-mark',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <svg viewBox="-1 -1 50 63" aria-hidden="true" focusable="false">
      <path
        class="page"
        stroke-width="2.5"
        d="M2 6a6 6 0 0 1 6-6h24l14 14v40a6 6 0 0 1-6 6H8a6 6 0 0 1-6-6z"
      />
      <path class="rule" d="M32 0v10a4 4 0 0 0 4 4h10z" />
      <rect class="rule" x="10" y="22" width="22" height="4" rx="2" />
      <rect class="soft" x="7" y="31" width="33" height="12" rx="3" />
      <rect class="accent" x="7" y="31" width="3" height="12" rx="1.5" />
      <rect class="accent" x="14" y="35" width="21" height="4" rx="2" />
      <rect class="rule" x="10" y="48" width="16" height="4" rx="2" />
    </svg>
  `,
  styles: `
    :host {
      display: inline-block;
      width: 1.2rem;
      height: 1.5rem;
    }
    svg {
      display: block;
      width: 100%;
      height: 100%;
    }
    .page {
      fill: var(--surface);
      stroke: var(--muted);
    }
    .rule {
      fill: var(--rule);
    }
    .soft {
      fill: var(--accent-soft);
    }
    .accent {
      fill: var(--accent);
    }
  `,
})
export class BrandMark {}
