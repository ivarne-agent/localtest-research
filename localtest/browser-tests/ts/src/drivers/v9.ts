// The driver for the current app frontend, as app-lib 9 serves it (path routing, designsystemet components).
import type { Locator, Page } from 'playwright-core';
import type { Json } from '../document.ts';
import type { Driver, DriverOptions, ErrorReportEntry, FillHints } from './driver.ts';

const css = (s: string) => s.replace(/(["\\])/g, '\\$1');

export function isoToDisplayDate(v: string): string {
  const m = /^(\d{4})-(\d{2})-(\d{2})/.exec(v);
  return m ? `${m[3]}.${m[2]}.${m[1]}` : v;
}

function valueList(v: Json): string[] {
  if (Array.isArray(v)) return v.map((x) => String(x));
  if (v === null || v === '') return [];
  if (typeof v === 'string') return v.split(',').map((x) => x.trim()).filter(Boolean);
  return [String(v)];
}

export class V9Driver implements Driver {
  readonly name: string = 'v9 (app-lib 9, current app frontend)';
  readonly page: Page;
  protected readonly opts: DriverOptions;
  private inflight = 0;
  private lastActivity = 0;

  constructor(page: Page, opts: DriverOptions) {
    this.page = page;
    this.opts = opts;
    const isSave = (url: string, method: string) => method !== 'GET' && /\/instances\/\d+\/[0-9a-f-]{36}\/data/.test(url);
    page.on('request', (r) => {
      if (isSave(r.url(), r.method())) {
        this.inflight++;
        this.lastActivity = Date.now();
      }
    });
    const done = (r: { url(): string; method(): string }) => {
      if (isSave(r.url(), r.method())) {
        this.inflight = Math.max(0, this.inflight - 1);
        this.lastActivity = Date.now();
      }
    };
    page.on('requestfinished', done);
    page.on('requestfailed', done);
  }

  protected query(): string {
    return this.opts.frontendVersion ? `?frontendVersion=${encodeURIComponent(this.opts.frontendVersion)}` : '';
  }

  protected instanceUrl(instanceId: string, task: string, pageId?: string): string {
    const p = pageId ? `/${encodeURIComponent(pageId)}` : '';
    return `${this.opts.appBase}/instance/${instanceId}/${task}${p}${this.query()}`;
  }

  protected comp(id: string): Locator {
    return this.page.locator(`[data-componentid="${css(id)}"]`).first();
  }

  async openInstance(instanceId: string, task: string, pageId?: string): Promise<void> {
    await this.page.goto(this.instanceUrl(instanceId, task, pageId));
    await this.waitForForm();
  }

  protected async waitForForm(): Promise<void> {
    const t = this.opts.timeoutMs;
    await this.page
      .locator('[data-componentid], #confirm-button, [data-testid="AltinnError"], [data-testid="presentation"]')
      .first()
      .waitFor({ timeout: t })
      .catch(async () => {
        const assets = await this.page.evaluate(() => [...document.scripts].map((s) => s.src).filter(Boolean));
        throw new Error(
          `the app frontend did not render within ${t} ms (scripts: ${assets.join(', ') || 'none'}). An app that does not ` +
            `bundle the frontend (an in-repo test app built from source) needs --frontend-version <published version>`,
        );
      });
    // The page renders in stages (options, expressions); wait for the requests to settle and the components to stop changing.
    await this.page.waitForLoadState('networkidle', { timeout: t }).catch(() => undefined);
    let last = -1;
    for (let i = 0; i < 40; i++) {
      const n = await this.page.locator('[data-componentid]').count();
      if (n === last) break;
      last = n;
      await this.page.waitForTimeout(250);
    }
  }

  async gotoPage(task: string, pageId: string): Promise<void> {
    if ((await this.currentPage()) === pageId) return;
    await this.waitForSaved();
    const m = /\/instance\/(\d+\/[0-9a-f-]{36})/.exec(this.page.url());
    if (!m) throw new Error(`not on an instance: ${this.page.url()}`);
    const url = this.instanceUrl(m[1], task, pageId);
    // The frontend's router follows history changes, so a page change keeps the app loaded.
    await this.page.evaluate((u) => {
      window.history.pushState({}, '', u);
      window.dispatchEvent(new PopStateEvent('popstate'));
    }, url);
    await this.page.waitForFunction((p) => decodeURIComponent(location.pathname).endsWith(`/${p}`), pageId, { timeout: this.opts.timeoutMs });
    await this.waitForForm();
  }

  async currentPage(): Promise<string | undefined> {
    const m = /\/instance\/\d+\/[0-9a-f-]{36}\/[^/]+\/([^/?#]+)/.exec(this.page.url());
    return m ? decodeURIComponent(m[1]) : undefined;
  }

  async isVisible(componentId: string): Promise<boolean> {
    const c = this.comp(componentId);
    if ((await c.count()) === 0) return false;
    // The wrapper can have no box of its own (display: contents); then it is visible when something in it is.
    return (await c.isVisible()) || (await c.locator('*:visible').count()) > 0;
  }

  async ensureRow(groupId: string, outer: number[], row: number, firstChildId: string): Promise<void> {
    if (await this.isVisible(firstChildId)) return;
    const gid = [groupId, ...outer].join('-');
    const body = this.page.locator(`#group-${css(gid)}-table-body`);
    const rows = body.locator(':scope > tr');
    const existing = (await body.count()) ? await rows.count() : 0;
    if (row < existing) {
      await rows.nth(row).locator('button').first().click();
    } else if (row === existing) {
      await this.page.locator(`#add-button-${css(gid)}`).click();
    } else {
      throw new Error(`group ${gid} has ${existing} row(s); cannot open row ${row} (rows are filled in order)`);
    }
    await this.comp(firstChildId).waitFor({ timeout: this.opts.timeoutMs });
  }

  async closeRows(): Promise<void> {
    // Rows stay open; the frontend saves on change. Nothing to do for v9.
  }

  async fill(componentType: string, id: string, value: Json, hints?: FillHints): Promise<void> {
    const t = componentType.toLowerCase();
    const root = this.comp(id);
    this.lastActivity = Date.now();
    if (t === 'input' || t === 'textarea') {
      const input = this.page.locator(`#${css(id)}`);
      const text = value === null ? '' : String(value);
      if (hints?.component?.formatting) {
        await input.click();
        await input.press('ControlOrMeta+a');
        await input.press('Backspace');
        if (text) await input.pressSequentially(text);
      } else {
        await input.fill(text);
      }
      await input.blur();
    } else if (t === 'datepicker') {
      const input = this.page.locator(`#${css(id)}`);
      await input.click();
      await input.press('ControlOrMeta+a');
      await input.press('Backspace');
      if (value) await input.pressSequentially(isoToDisplayDate(String(value)));
      await input.blur();
    } else if (t === 'dropdown' || t === 'multipleselect') {
      const input = this.page.locator(`#${css(id)}`);
      for (const v of valueList(value)) {
        await input.click();
        const opt = root.locator(`u-option[value="${css(v)}"]`);
        await opt.first().waitFor({ state: 'attached', timeout: this.opts.timeoutMs }).catch(() => {
          throw new Error(`${id}: no option with value ${JSON.stringify(v)}`);
        });
        await opt.first().click();
      }
      await this.page.keyboard.press('Escape');
    } else if (t === 'radiobuttons') {
      const v = valueList(value)[0];
      const radio = root.locator(`input[type=radio][value="${css(v ?? '')}"]`);
      if ((await radio.count()) === 0) throw new Error(`${id}: no radio button with value ${JSON.stringify(v)}`);
      await radio.first().check();
    } else if (t === 'checkboxes') {
      const want = new Set(valueList(value));
      const boxes = root.locator('input[type=checkbox]');
      const n = await boxes.count();
      const seen = new Set<string>();
      for (let i = 0; i < n; i++) {
        const b = boxes.nth(i);
        const v = (await b.getAttribute('value')) ?? '';
        seen.add(v);
        if (want.has(v)) await b.check();
        else if (await b.isChecked()) await b.uncheck();
      }
      const missing = [...want].filter((v) => !seen.has(v));
      if (missing.length) throw new Error(`${id}: no checkbox with value ${missing.join(', ')}`);
    } else {
      throw new Error(`component type ${componentType} (${id}) is not filled from data by ${this.name}; use a fill step`);
    }
    this.lastActivity = Date.now();
  }

  async upload(componentId: string, files: string[]): Promise<void> {
    const before = await this.page.locator(`[data-componentid="${css(componentId)}"] [data-testid="status-success"]`).count();
    await this.page.locator(`input[type=file]#${css(componentId)}`).setInputFiles(files);
    this.lastActivity = Date.now();
    await this.page
      .waitForFunction(
        ([id, n]) => document.querySelectorAll(`[data-componentid="${id}"] [data-testid="status-success"]`).length >= n,
        [componentId, before + files.length] as const,
        { timeout: this.opts.timeoutMs },
      )
      .catch(() => undefined);
  }

  async componentMessages(componentId: string): Promise<string[]> {
    const el = this.page.locator(`[id="${css(componentId)}-validations"]`);
    if ((await el.count()) === 0) return [];
    const text = await el.first().innerText();
    return text.split('\n').map((s) => s.trim()).filter(Boolean);
  }

  async errorReport(): Promise<ErrorReportEntry[] | null> {
    const report = this.page.locator('[data-testid="ErrorReport"]');
    if ((await report.count()) === 0 || !(await report.first().isVisible())) return null;
    const items = report.locator('li');
    const out: ErrorReportEntry[] = [];
    for (let i = 0; i < (await items.count()); i++) {
      const li = items.nth(i);
      const target = li.locator('[data-target-node]');
      out.push({
        message: (await li.innerText()).trim(),
        componentId: (await target.count()) ? ((await target.first().getAttribute('data-target-node')) ?? undefined) : undefined,
      });
    }
    return out;
  }

  async click(componentId: string): Promise<void> {
    await this.waitForSaved();
    const own = this.page.locator(`button#${css(componentId)}`);
    const target = (await own.count()) ? own.first() : this.comp(componentId).locator('button').first();
    await target.click();
    this.lastActivity = Date.now();
  }

  async clickDefaultAction(action: string): Promise<boolean> {
    if (action !== 'confirm') return false;
    const b = this.page.locator('#confirm-button');
    if ((await b.count()) === 0) return false;
    await b.click();
    return true;
  }

  async hasText(text: string): Promise<boolean> {
    if (await this.page.getByText(text, { exact: false }).first().isVisible().catch(() => false)) return true;
    // What a user sees in a field is its value, which is not text content.
    return this.page.evaluate((t) => {
      const norm = (s: string) => s.replace(/\s+/g, ' ');
      return [...document.querySelectorAll('input, textarea')].some((e) => {
        const el = e as HTMLInputElement;
        return el.type !== 'hidden' && el.offsetParent !== null && norm(el.value).includes(norm(t));
      });
    }, text);
  }

  async waitForSaved(): Promise<void> {
    const deadline = Date.now() + this.opts.timeoutMs;
    // The frontend saves a change after a short debounce; wait for quiet, then for the saves to finish.
    while (Date.now() < deadline) {
      if (this.inflight === 0 && Date.now() - this.lastActivity > 1000) return;
      await this.page.waitForTimeout(100);
    }
  }
}
