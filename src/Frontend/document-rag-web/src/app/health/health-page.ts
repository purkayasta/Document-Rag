import { ChangeDetectionStrategy, Component, computed } from '@angular/core';
import { httpResource } from '@angular/common/http';
import { API_BASE, getErrorMessage } from '../core/api-error';
import type { HealthReport } from '../core/models';
import { Icon } from '../shared/icon';

const CHECKS: { key: keyof HealthReport; label: string; role: string }[] = [
  { key: 'database', label: 'Database', role: 'Stores documents, passages and conversations' },
  {
    key: 'embeddingModel',
    label: 'Embedding model',
    role: 'Turns questions and passages into searchable vectors',
  },
  { key: 'chatModel', label: 'Chat model', role: 'Writes the answers' },
  {
    key: 'enrichmentModel',
    label: 'Summary model',
    role: 'Summarises each document while it’s indexed',
  },
];

@Component({
  selector: 'app-health-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Icon],
  templateUrl: './health-page.html',
  styleUrl: './health-page.scss',
})
export class HealthPage {
  protected readonly report = httpResource<HealthReport>(() => `${API_BASE}/health`);

  protected readonly checks = computed(() => {
    if (!this.report.hasValue()) return [];
    const report = this.report.value();
    return CHECKS.map((check) => ({ ...check, ...report[check.key] }));
  });
  protected readonly failing = computed(() => this.checks().filter((c) => !c.ok).length);
  protected readonly errorMessage = computed(() => {
    const error = this.report.error();
    return error ? getErrorMessage(error, 'The server didn’t answer.') : null;
  });
}
