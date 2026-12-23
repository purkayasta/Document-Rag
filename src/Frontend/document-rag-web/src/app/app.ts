import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  Injector,
  afterNextRender,
  computed,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router, RouterOutlet } from '@angular/router';
import { filter, map } from 'rxjs';
import { Icon } from './shared/icon';
import { ToastOutlet } from './shared/toast-outlet';
import { Sidebar } from './shell/sidebar';

const CHAT_URL = /^\/chat\/(\d+)/;

@Component({
  selector: 'app-root',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterOutlet, Sidebar, ToastOutlet, Icon],
  templateUrl: './app.html',
  styleUrl: './app.scss',
  host: { '(document:keydown.escape)': 'closeDrawer()' },
})
export class App {
  private readonly router = inject(Router);
  private readonly injector = inject(Injector);
  private readonly url = toSignal(
    this.router.events.pipe(
      filter((event) => event instanceof NavigationEnd),
      map((event) => event.urlAfterRedirects),
    ),
    { initialValue: this.router.url },
  );

  private readonly sidebar = viewChild.required<Sidebar, ElementRef<HTMLElement>>(Sidebar, {
    read: ElementRef,
  });
  private readonly menuButton = viewChild.required<ElementRef<HTMLButtonElement>>('menuButton');

  protected readonly drawerOpen = signal(false);
  protected readonly activeSessionId = computed(() => {
    const match = CHAT_URL.exec(this.url());
    return match ? Number(match[1]) : null;
  });

  protected openDrawer(): void {
    this.drawerOpen.set(true);
    // Move focus into the drawer once it's visible, so keyboard users land in it.
    afterNextRender(
      () => this.sidebar().nativeElement.querySelector<HTMLElement>('button, a[href]')?.focus(),
      { injector: this.injector },
    );
  }

  protected closeDrawer(): void {
    if (!this.drawerOpen()) return;
    const focusWasInside = this.sidebar().nativeElement.contains(document.activeElement);
    this.drawerOpen.set(false);
    // Hand focus back to the menu button so it isn't left on an element that's now hidden.
    if (focusWasInside) this.menuButton().nativeElement.focus();
  }
}
