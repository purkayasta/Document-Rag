import { ChangeDetectionStrategy, Component } from '@angular/core';

/**
 * Illustration for the new-chat screen: retrieved passages in a document lead to the sentences of
 * an answer that cite them. The right half of the README banner (`docs/assets/banner.svg`), drawn
 * with the app's theme variables.
 */
@Component({
  selector: 'app-welcome-art',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <svg viewBox="600 56 630 308" aria-hidden="true" focusable="false">
      <g class="ui" font-size="10" font-weight="700">
        <g transform="rotate(-10 700 230)">
          <rect
            class="page-back"
            stroke-width="1.5"
            x="612"
            y="104"
            width="170"
            height="226"
            rx="10"
          />
          <rect class="rule" x="628" y="120" width="40" height="18" rx="5" />
          <text class="muted" x="636" y="133">DOCX</text>
        </g>
        <g transform="rotate(-4.5 700 230)">
          <rect
            class="page-back"
            stroke-width="1.5"
            x="616"
            y="100"
            width="170"
            height="226"
            rx="10"
          />
          <rect class="rule" x="632" y="116" width="30" height="18" rx="5" />
          <text class="muted" x="640" y="129">MD</text>
        </g>

        <rect class="page" stroke-width="1.5" x="620" y="96" width="170" height="226" rx="10" />
        <rect class="soft" x="636" y="112" width="34" height="18" rx="5" />
        <text class="accent" x="643" y="125">PDF</text>
        <rect class="rule" x="678" y="118" width="70" height="6" rx="3" />

        <rect class="rule" x="636" y="150" width="134" height="6" rx="3" />
        <rect class="rule" x="636" y="166" width="118" height="6" rx="3" />
        <rect class="soft" x="630" y="178" width="154" height="30" rx="6" />
        <rect class="accent" x="630" y="178" width="3" height="30" rx="1.5" />
        <rect class="accent" opacity="0.6" x="640" y="184" width="120" height="6" rx="3" />
        <rect class="accent" opacity="0.6" x="640" y="196" width="96" height="6" rx="3" />
        <rect class="rule" x="636" y="220" width="128" height="6" rx="3" />
        <rect class="rule" x="636" y="236" width="140" height="6" rx="3" />
        <rect class="rule" x="636" y="252" width="88" height="6" rx="3" />
        <rect class="soft" x="630" y="264" width="154" height="30" rx="6" />
        <rect class="accent" x="630" y="264" width="3" height="30" rx="1.5" />
        <rect class="accent" opacity="0.6" x="640" y="270" width="110" height="6" rx="3" />
        <rect class="accent" opacity="0.6" x="640" y="282" width="128" height="6" rx="3" />
        <rect class="rule" x="636" y="304" width="100" height="6" rx="3" />
      </g>

      <g class="link" fill="none" stroke-width="2" stroke-linecap="round" stroke-dasharray="1 6">
        <path d="M790 193 C 826 193, 826 198, 862 198" />
        <path d="M790 279 C 838 279, 824 224, 862 224" />
      </g>
      <circle class="accent" cx="790" cy="193" r="4" />
      <circle class="accent" cx="790" cy="279" r="4" />

      <rect class="card" stroke-width="1.5" x="862" y="64" width="354" height="292" rx="16" />
      <rect class="accent" x="976" y="86" width="218" height="40" rx="14" />
      <text class="ui on-accent" x="992" y="111" font-size="15">What’s the notice period?</text>

      <g class="read ink" font-size="17">
        <text x="886" y="172">Three months’ notice, given in</text>
        <text x="886" y="198">
          writing
          <tspan class="ui accent" font-size="12" font-weight="700" dy="-5">1</tspan>
          <tspan dy="5">. Two weeks while you are</tspan>
        </text>
        <text x="886" y="224">
          on probation
          <tspan class="ui accent" font-size="12" font-weight="700" dy="-5">2</tspan>
          <tspan dy="5">.</tspan>
        </text>
      </g>

      <rect class="rule" x="886" y="246" width="306" height="1" />
      <text class="ui muted" x="886" y="270" font-size="12" font-weight="600">Sources</text>
      <g class="ui">
        <rect class="pill" x="886" y="282" width="148" height="52" rx="9" />
        <text class="ink" x="900" y="303" font-size="13">contract.pdf</text>
        <rect class="rule" x="900" y="315" width="84" height="5" rx="2.5" />
        <rect class="accent" x="900" y="315" width="77" height="5" rx="2.5" />
        <text class="muted mono" x="992" y="321" font-size="11">92%</text>
        <rect class="pill" x="1044" y="282" width="148" height="52" rx="9" />
        <text class="ink" x="1058" y="303" font-size="13">handbook.md</text>
        <rect class="rule" x="1058" y="315" width="84" height="5" rx="2.5" />
        <rect class="accent" x="1058" y="315" width="66" height="5" rx="2.5" />
        <text class="muted mono" x="1150" y="321" font-size="11">78%</text>
      </g>
    </svg>
  `,
  styles: `
    :host {
      display: block;
    }
    svg {
      display: block;
      width: 100%;
      height: auto;
    }
    .page,
    .card,
    .pill {
      fill: var(--surface);
      stroke: var(--rule);
    }
    .page-back {
      fill: var(--canvas);
      stroke: var(--rule);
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
    .link {
      stroke: var(--accent);
    }
    .on-accent {
      fill: var(--accent-ink);
    }
    .ink {
      fill: var(--ink);
    }
    .muted {
      fill: var(--muted);
    }
    .ui {
      font-family: var(--font-ui);
    }
    .read {
      font-family: var(--font-read);
    }
    .mono {
      font-family: var(--font-mono);
    }
  `,
})
export class WelcomeArt {}
