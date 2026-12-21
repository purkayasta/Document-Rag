import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { Router, RouterLink } from '@angular/router';

@Component({
  selector: 'app-not-found-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink],
  template: `
    <div class="wrap">
      <h1>Nothing here</h1>
      <p>
        No page lives at <code>{{ path }}</code>. It may have been a conversation that was deleted.
      </p>
      <a class="btn primary" routerLink="/">Start a new chat</a>
    </div>
  `,
  styles: `
    :host {
      display: block;
      height: 100%;
    }
    .wrap {
      display: flex;
      flex-direction: column;
      align-items: center;
      justify-content: center;
      height: 100%;
      padding: 2rem;
      text-align: center;
    }
    h1 {
      margin: 0 0 0.5rem;
      font-family: var(--font-read);
      font-weight: 500;
      font-size: 1.8rem;
    }
    p {
      margin: 0 0 1.5rem;
      color: var(--muted);
      max-width: 28rem;
    }
    code {
      font-family: var(--font-mono);
      font-size: 0.85em;
      padding: 0.1em 0.35em;
      border-radius: 5px;
      background: var(--sunken);
    }
    a {
      text-decoration: none;
    }
  `,
})
export class NotFoundPage {
  protected readonly path = inject(Router).url;
}
