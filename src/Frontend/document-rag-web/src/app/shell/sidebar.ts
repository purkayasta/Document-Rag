import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  input,
  output,
  signal,
} from '@angular/core';
import { Router, RouterLink, RouterLinkActive } from '@angular/router';
import type { SessionListItem } from '../core/models';
import { SessionStore } from '../core/session-store';
import { ThemeService } from '../core/theme';
import { BrandMark } from '../shared/brand-mark';
import { ConfirmDialog } from '../shared/confirm-dialog';
import { Icon, type IconName } from '../shared/icon';
import { SessionItem } from './session-item';

const THEME_ICONS: Record<string, IconName> = { system: 'monitor', light: 'sun', dark: 'moon' };
const THEME_LABELS: Record<string, string> = {
  system: 'System theme',
  light: 'Light theme',
  dark: 'Dark theme',
};

@Component({
  selector: 'app-sidebar',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink, RouterLinkActive, Icon, SessionItem, ConfirmDialog, BrandMark],
  templateUrl: './sidebar.html',
  styleUrl: './sidebar.scss',
})
export class Sidebar {
  protected readonly store = inject(SessionStore);
  protected readonly theme = inject(ThemeService);
  private readonly router = inject(Router);

  readonly activeSessionId = input<number | null>(null);
  /** Emitted after any navigation so the mobile drawer can close. */
  readonly navigated = output<void>();

  protected readonly pendingDelete = signal<SessionListItem | null>(null);
  protected readonly confirmOpen = signal(false);
  protected readonly themeIcon = computed(() => THEME_ICONS[this.theme.preference()]);
  protected readonly themeLabel = computed(() => THEME_LABELS[this.theme.preference()]);

  protected async startNewChat(): Promise<void> {
    await this.router.navigate(['/']);
    this.navigated.emit();
  }

  protected askToDelete(session: SessionListItem): void {
    this.pendingDelete.set(session);
    this.confirmOpen.set(true);
  }

  protected async deletePendingSession(): Promise<void> {
    const session = this.pendingDelete();
    if (session === null) return;
    const deleted = await this.store.deleteSession(session.id);
    if (deleted && session.id === this.activeSessionId()) await this.router.navigate(['/']);
  }
}
