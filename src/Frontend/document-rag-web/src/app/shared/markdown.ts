/**
 * A small markdown-to-HTML renderer covering what the assistant writes: headings, paragraphs,
 * emphasis, inline code, fenced code, block quotes, nested lists, GFM tables, rules and links.
 * All text is HTML-escaped before any tag is produced, so model output can't inject markup.
 */

const ESCAPES: Record<string, string> = {
  '&': '&amp;',
  '<': '&lt;',
  '>': '&gt;',
  '"': '&quot;',
  "'": '&#39;',
};

export function escapeHtml(text: string): string {
  return text.replace(/[&<>"']/g, (c) => ESCAPES[c]);
}

const SAFE_URL = /^(https?:|mailto:|\/|#)/i;

/** Bold, italic and strikethrough on escaped text. */
function applyEmphasis(html: string): string {
  return html
    .replace(
      /\*\*(.+?)\*\*|__(.+?)__/g,
      (_, a?: string, b?: string) => `<strong>${a ?? b}</strong>`,
    )
    .replace(/(^|[^*\w])\*(?!\s)(.+?)\*(?!\w)/g, '$1<em>$2</em>')
    .replace(/(^|[^_\w])_(?!\s)(.+?)_(?!\w)/g, '$1<em>$2</em>')
    .replace(/~~(.+?)~~/g, '<del>$1</del>');
}

/** Inline formatting on one line of already-split block text. */
export function renderInline(text: string): string {
  // Code spans and whole links are set aside as \u0000n\u0000 placeholders so emphasis never reaches
  // inside them (NULs are stripped from the input, so model output can't forge a placeholder).
  const held: string[] = [];
  const hold = (html: string) => `\u0000${held.push(html) - 1}\u0000`;
  const restore = (html: string) =>
    html.replace(/\u0000(\d+)\u0000/g, (_, i: string) => held[Number(i)]);

  const html = escapeHtml(text.replace(/\u0000/g, ''))
    .replace(/`([^`]+)`/g, (_, code: string) => hold(`<code>${code}</code>`))
    .replace(/\[([^\]]+)\]\(([^)\s]+)\)/g, (match, label: string, url: string) =>
      // The label gets its own emphasis pass, so a * or _ can't pair across the link's edges.
      SAFE_URL.test(url)
        ? hold(
            `<a href="${url}" target="_blank" rel="noopener noreferrer">${restore(applyEmphasis(label))}</a>`,
          )
        : match,
    );

  return restore(applyEmphasis(html));
}

const FENCE = /^\s*(```|~~~)\s*([\w+-]*)\s*$/;
const HEADING = /^(#{1,6})\s+(.*?)\s*#*\s*$/;
const RULE = /^\s*([-*_])(\s*\1){2,}\s*$/;
const LIST_ITEM = /^(\s*)([-*+]|\d+[.)])\s+(.*)$/;
const QUOTE = /^\s*>\s?(.*)$/;
const TABLE_DIVIDER = /^\s*\|?\s*:?-+:?\s*(\|\s*:?-+:?\s*)*\|?\s*$/;

function splitRow(row: string): string[] {
  return row
    .trim()
    .replace(/^\||\|$/g, '')
    .split(/(?<!\\)\|/)
    .map((cell) => cell.trim().replace(/\\\|/g, '|'));
}

function renderTable(header: string, divider: string, rows: string[]): string {
  const aligns = splitRow(divider).map((cell) =>
    cell.startsWith(':') && cell.endsWith(':') ? 'center' : cell.endsWith(':') ? 'right' : null,
  );
  const cell = (tag: string, text: string, i: number) =>
    `<${tag}${aligns[i] ? ` class="align-${aligns[i]}"` : ''}>${renderInline(text)}</${tag}>`;
  const head = splitRow(header)
    .map((text, i) => cell('th', text, i))
    .join('');
  const body = rows
    .map(
      (row) =>
        `<tr>${splitRow(row)
          .map((text, i) => cell('td', text, i))
          .join('')}</tr>`,
    )
    .join('');
  return `<div class="md-table"><table><thead><tr>${head}</tr></thead><tbody>${body}</tbody></table></div>`;
}

interface ListLine {
  indent: number;
  ordered: boolean;
  text: string;
}

/** Builds nested lists from items whose indentation sets their depth. */
function renderList(items: ListLine[]): string {
  let html = '';
  let i = 0;
  const render = (indent: number): string => {
    const ordered = items[i].ordered;
    let out = ordered ? '<ol>' : '<ul>';
    while (i < items.length && items[i].indent >= indent) {
      const item = items[i++];
      out += `<li>${renderInline(item.text)}`;
      if (i < items.length && items[i].indent > item.indent) out += render(items[i].indent);
      out += '</li>';
    }
    return out + (ordered ? '</ol>' : '</ul>');
  };
  while (i < items.length) html += render(items[i].indent);
  return html;
}

export function renderMarkdown(source: string): string {
  const lines = source
    .replace(/\u0000/g, '')
    .replace(/\r\n?/g, '\n')
    .split('\n');
  const blocks: string[] = [];
  let paragraph: string[] = [];

  const flushParagraph = () => {
    if (paragraph.length > 0) blocks.push(`<p>${paragraph.map(renderInline).join('<br>')}</p>`);
    paragraph = [];
  };

  for (let i = 0; i < lines.length; i++) {
    const line = lines[i];

    const fence = FENCE.exec(line);
    if (fence) {
      flushParagraph();
      const code: string[] = [];
      while (++i < lines.length && !lines[i].trim().startsWith(fence[1])) code.push(lines[i]);
      // Angular's sanitizer drops data-* and style attributes, so the language is a real element.
      const lang = fence[2] ? `<span class="code-lang">${escapeHtml(fence[2])}</span>` : '';
      blocks.push(`<pre>${lang}<code>${escapeHtml(code.join('\n'))}</code></pre>`);
      continue;
    }

    if (line.trim() === '') {
      flushParagraph();
      continue;
    }

    const heading = HEADING.exec(line);
    if (heading) {
      flushParagraph();
      const level = heading[1].length;
      blocks.push(`<h${level}>${renderInline(heading[2])}</h${level}>`);
      continue;
    }

    if (RULE.test(line)) {
      flushParagraph();
      blocks.push('<hr>');
      continue;
    }

    if (line.includes('|') && i + 1 < lines.length && TABLE_DIVIDER.test(lines[i + 1])) {
      flushParagraph();
      const header = line;
      const divider = lines[++i];
      const rows: string[] = [];
      while (i + 1 < lines.length && lines[i + 1].includes('|') && lines[i + 1].trim() !== '')
        rows.push(lines[++i]);
      blocks.push(renderTable(header, divider, rows));
      continue;
    }

    if (QUOTE.test(line)) {
      flushParagraph();
      const quoted: string[] = [];
      while (i < lines.length && QUOTE.test(lines[i])) quoted.push(QUOTE.exec(lines[i++])![1]);
      i--;
      blocks.push(`<blockquote>${renderMarkdown(quoted.join('\n'))}</blockquote>`);
      continue;
    }

    if (LIST_ITEM.test(line)) {
      flushParagraph();
      const items: ListLine[] = [];
      while (i < lines.length) {
        const match = LIST_ITEM.exec(lines[i]);
        if (match) {
          items.push({ indent: match[1].length, ordered: /\d/.test(match[2]), text: match[3] });
        } else if (lines[i].trim() !== '' && /^\s+/.test(lines[i]) && items.length > 0) {
          items[items.length - 1].text += ' ' + lines[i].trim(); // continuation line
        } else {
          break;
        }
        i++;
      }
      i--;
      blocks.push(renderList(items));
      continue;
    }

    paragraph.push(line);
  }

  flushParagraph();
  return blocks.join('');
}
