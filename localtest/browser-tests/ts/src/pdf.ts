// The text of a PDF, page by page, and the `expect.pdf.contains` match (../../spec/semantics.md, "expect").
import { createRequire } from 'node:module';
import path from 'node:path';

export async function pdfText(bytes: Uint8Array): Promise<string> {
  const pdfjs = await import('pdfjs-dist/legacy/build/pdf.mjs');
  const root = path.dirname(createRequire(import.meta.url).resolve('pdfjs-dist/package.json'));
  const doc = await pdfjs.getDocument({
    data: bytes,
    useSystemFonts: false,
    cMapUrl: `${path.join(root, 'cmaps')}/`,
    cMapPacked: true,
    standardFontDataUrl: `${path.join(root, 'standard_fonts')}/`,
  }).promise;
  const pages: string[] = [];
  for (let i = 1; i <= doc.numPages; i++) {
    // Without normalization pdfjs keeps private-use characters: the app frontend's font alternates (Inter's "l" with
    // cv05) are written by Chromium as U+E050 and would otherwise vanish. Items carry their own spaces.
    const content = await (await doc.getPage(i)).getTextContent({ disableNormalization: true });
    pages.push(content.items.map((it) => ('str' in it ? it.str + (it.hasEOL ? '\n' : '') : '')).join(''));
  }
  await doc.cleanup();
  return pages.join('\n');
}

const PRIVATE_USE = /[-]/;

function collapse(s: string): string {
  return s.replace(/\s+/g, ' ').trim();
}

/**
 * Whether the PDF text holds `expected`, white space collapsed in both; a private-use character in the PDF (a font's
 * alternate glyph without a Unicode mapping) matches any one character of `expected`.
 */
export function pdfContains(text: string, expected: string): boolean {
  const t = collapse(text), e = collapse(expected);
  if (!e) return true;
  if (!PRIVATE_USE.test(t)) return t.includes(e);
  const esc = (c: string) => c.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
  const re = new RegExp([...e].map((c) => `(?:${esc(c)}|[\\uE000-\\uF8FF])`).join(''), 'u');
  return re.test(t);
}
