// The driver for the current app frontend, as app-lib 9 serves it (path routing, designsystemet components).
import type { Locator, Page } from 'playwright-core';
import type { Json } from '../document.ts';
import { PageHidden, type Driver, type DriverOptions, type ErrorReportEntry, type FillHints } from './driver.ts';

const css = (s: string) => s.replace(/(["\\])/g, '\\$1');

/**
 * `YYYY-MM-DD` as typed into a Datepicker: in the component's `format` (`DD/MM/YYYY`, `dd.MM.yyyy`, `MM/DD/YYYY`; day,
 * month and year tokens in either case), else `DD.MM.YYYY`, the frontend's default for nb.
 */
export function isoToDisplayDate(v: string, format?: string): string {
  const m = /^(\d{4})-(\d{2})-(\d{2})/.exec(v);
  if (!m) return v;
  const f = typeof format === 'string' && /y{2,4}/i.test(format) ? format : 'DD.MM.YYYY';
  return f.replace(/y{4}|y{2}|d{1,2}|M{1,2}/gi, (tok) => {
    const k = tok[0].toLowerCase();
    if (k === 'y') return tok.length === 2 ? m[1].slice(2) : m[1];
    if (k === 'd') return m[3];
    return m[2];
  });
}

/** `HH:mm` or `HH:mm:ss` (24 h) → its parts. */
export function timeParts(v: string): string[] {
  const m = /^(\d{1,2}):(\d{2})(?::(\d{2}))?$/.exec(v.trim());
  if (!m) throw new Error(`time ${JSON.stringify(v)} is not HH:mm or HH:mm:ss`);
  return [m[1].padStart(2, '0'), m[2], ...(m[3] ? [m[3]] : [])];
}

/** Address binding key → the input's id prefix in the frontend. */
const ADDRESS_INPUT: Record<string, string> = {
  address: 'address_address_', careOf: 'address_care_of_', zipCode: 'address_zip_code_', postPlace: 'address_post_place_',
  houseNumber: 'address_house_number_',
};

function valueList(v: Json): string[] {
  if (Array.isArray(v)) return v.map((x) => String(x));
  if (v === null || v === '') return [];
  if (typeof v === 'string') return v.split(',').map((x) => x.trim()).filter(Boolean);
  return [String(v)];
}

/** Whether a URL is the app frontend on this instance (`partyId/guid`; v9: in the path, v8: in the hash). */
export function urlOnInstance(url: string, instanceId: string): boolean {
  const at = `/instance/${instanceId}`;
  const i = url.indexOf(at);
  return i >= 0 && /^(?:[/?#]|$)/.test(url.slice(i + at.length));
}

/** Whether a URL is the app frontend on this instance's task (any page of it). */
export function urlOnTask(url: string, instanceId: string, task: string): boolean {
  return urlOnInstance(url, `${instanceId}/${task}`);
}

export class V9Driver implements Driver {
  readonly name: string = 'v9 (app-lib 9, current app frontend)';
  readonly page: Page;
  protected readonly opts: DriverOptions;
  private inflight = 0;
  private lastActivity = 0;
  /** How long the frontend gets to follow the process to a new task by itself before the driver opens the task. */
  protected static readonly FOLLOW_MS = 10_000;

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
    // An app the frontend cannot render (a layout error, a failed request) shows an error page instead of the form.
    const error = this.page.locator('[data-testid="AltinnError"]');
    if (await error.first().isVisible().catch(() => false)) {
      const details = this.page.getByRole('button', { name: /detaljer|details/i });
      if (await details.first().isVisible().catch(() => false)) await details.first().click().catch(() => undefined);
      const text = (await error.first().innerText().catch(() => '')).replace(/\s+/g, ' ').trim();
      throw new Error(`the app frontend shows an error page instead of the form: ${text.slice(0, 400)}`);
    }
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
    // A hidden page is not routed to: the frontend stays on (or returns to) a shown page.
    const shown = await this.page
      .waitForFunction((p) => decodeURIComponent(location.pathname).endsWith(`/${p}`), pageId, { timeout: 5000 })
      .then(() => true, () => false);
    if (!shown) {
      await this.waitForForm();
      throw new PageHidden(`page ${pageId} is not shown (hidden by an expression?)`);
    }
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

  /**
   * Make the group's table show: with `edit.mode: hideTable` the table is replaced by the open row's editor, so close
   * that with its save button first. Returns false when the group renders no table (`showAll`: every row open).
   */
  private async showTable(gid: string): Promise<boolean> {
    const body = this.page.locator(`#group-${css(gid)}-table-body`);
    if ((await body.count()) > 0) return true;
    // The open row's save button: save-button-<group>-<row> (the row's indexed id).
    const save = this.page.locator(`button[id^="save-button-${css(gid)}-"]:visible, button[id="save-button-${css(gid)}"]:visible`).first();
    if (await save.isVisible().catch(() => false)) {
      await save.click();
      await body.waitFor({ timeout: 5000 }).catch(() => undefined);
      if ((await body.count()) === 0 && (await save.isVisible().catch(() => false))) {
        const msgs = await this.page.locator(`[id^="group-edit-container-${css(gid)}-"] [id$="-validations"]`).allInnerTexts().catch(() => []);
        throw new Error(`group ${gid}: the open row could not be closed (validateOnSaveRow refused it${msgs.length ? `: ${msgs.join('; ').replace(/\s+/g, ' ')}` : ''}); supply its required fields first`);
      }
    }
    return (await body.count()) > 0;
  }

  /** The open row editors of a group (one per row in showAll mode). */
  private editors(gid: string): Locator {
    return this.page.locator(`[id^="group-edit-container-${css(gid)}-"]`);
  }

  async ensureRow(groupId: string, outer: number[], row: number, firstChildId: string): Promise<void> {
    if (await this.isVisible(firstChildId)) return;
    const gid = [groupId, ...outer].join('-');
    const hasTable = await this.showTable(gid);
    if (!hasTable && (await this.editors(gid).count()) > row) {
      throw new Error(`group ${gid}: row ${row} is open but ${firstChildId} is not visible`);
    }
    if (await this.isVisible(firstChildId)) return;
    const body = this.page.locator(`#group-${css(gid)}-table-body`);
    const rows = body.locator(':scope > tr');
    const existing = (await body.count()) ? await rows.count() : await this.editors(gid).count();
    if (row < existing) {
      // The row's edit button: it carries aria-expanded and sits in the button columns after the data cells, which
      // can hold buttons of their own (a validation popover, a multi-select's popover, also with aria-expanded).
      const tr = rows.nth(row);
      const edit = tr.locator('button[aria-expanded]');
      await ((await edit.count()) ? edit.last() : tr.locator('button').first()).click();
    } else if (row === existing) {
      await this.page.locator(`#add-button-${css(gid)}`).click();
      this.lastActivity = Date.now();
      await this.comp(firstChildId).waitFor({ timeout: this.opts.timeoutMs });
      // The new row shows at once, but the add button's handler awaits the row's save and then focuses the row's first
      // field. A fill in that window loses its text to that field: Playwright's fill focuses its input and inserts the
      // text in a second call, into whatever has the focus then (once "25Klær": servicesAndGoods' text appended to
      // niceClassificationNumber). So the row is filled after the save, once the focus has moved into it (a frontend
      // that does not move it costs the short wait).
      await this.waitForSaved();
      await this.page
        .waitForFunction((id) => !!document.activeElement?.closest(`[data-componentid="${id}"]`), css(firstChildId), { timeout: 3000 })
        .catch(() => undefined);
      return;
    } else {
      throw new Error(`group ${gid} has ${existing} row(s); cannot open row ${row} (rows are filled in order)`);
    }
    await this.comp(firstChildId).waitFor({ timeout: this.opts.timeoutMs });
  }

  async deleteRow(groupId: string, outer: number[], row: number | undefined): Promise<void> {
    await this.waitForSaved();
    const gid = [groupId, ...outer].join('-');
    const hasTable = await this.showTable(gid);
    // showAll mode: no table, every row is an open editor with its own delete button.
    const rowSel = hasTable ? `#group-${gid}-table-body > tr` : `[id^="group-edit-container-${gid}-"]`;
    const rows = this.page.locator(hasTable ? `#group-${css(gid)}-table-body > tr` : `[id^="group-edit-container-${css(gid)}-"]`);
    const count = await rows.count();
    if (row === undefined) {
      for (let i = count - 1; i >= 0; i--) await this.deleteRow(groupId, outer, i);
      return;
    }
    if (row >= count) throw new Error(`group ${gid} has ${count} row(s); there is no row ${row} to delete`);
    const tr = rows.nth(row);
    const button = tr
      .locator('button[popovertarget^="delete-warning-popover-"], button[data-testid="delete-button"]')
      .or(tr.getByRole('button', { name: /slett|delete|fjern/i }))
      .first();
    if ((await button.count()) === 0) {
      throw new Error(`group ${gid} offers no delete button for row ${row} (edit.deleteButton false, or the row is read-only)`);
    }
    await button.click();
    this.lastActivity = Date.now();
    // With edit.alertOnDelete the frontend asks first; confirm in its popover.
    const confirm = this.page.locator('[id^="delete-warning-popover-"] button').filter({ hasText: /slett|delete|ja|yes/i }).first();
    if (await confirm.isVisible({ timeout: 1000 }).catch(() => false)) await confirm.click();
    await this.page
      .waitForFunction(([sel, n]) => document.querySelectorAll(sel).length < n, [rowSel, count] as const, { timeout: this.opts.timeoutMs })
      .catch(() => {
        throw new Error(`group ${gid}: row ${row} was not deleted (still ${count} row(s))`);
      });
    this.lastActivity = Date.now();
  }

  async pay(instanceId: string, task: string, outcome: 'paid' | 'cancelled' | 'declined'): Promise<string> {
    const isProvider = (url: string) => url.includes('/localtest/api/nets/hostedpaymentpage');
    const onProvider = () => isProvider(this.page.url());
    if (!onProvider()) {
      // While the frontend shows this instance it navigates by itself: to the new task after the submit that moved the
      // process (a step ends when the process has moved, which can be before the frontend has followed), and on the
      // payment task straight on to the provider (the pay action, then window.location.assign). A goto then races that
      // navigation and fails as interrupted (net::ERR_ABORTED). So the task is opened only when the frontend is not on
      // the instance, or has not followed to the task within FOLLOW_MS.
      const url = this.page.url();
      let open = !urlOnInstance(url, instanceId);
      if (!open && !urlOnTask(url, instanceId, task)) {
        const followed = await this.page
          .waitForURL((u) => isProvider(u.toString()) || urlOnTask(u.toString(), instanceId, task), {
            timeout: V9Driver.FOLLOW_MS,
            waitUntil: 'commit',
          })
          .then(() => true, () => false);
        open = !followed;
      }
      // 'commit': the frontend's own redirect to the provider comes after the page has loaded, and the loop waits for it.
      if (open) await this.page.goto(this.instanceUrl(instanceId, task), { waitUntil: 'commit' });
      const deadline = Date.now() + this.opts.timeoutMs;
      while (!onProvider() && Date.now() < deadline) {
        // The frontend starts a new payment by itself; an existing unpaid one shows its pay button.
        const payButton = this.page.getByRole('button', { name: /^(betal|pay)$/i });
        if (await payButton.first().isVisible().catch(() => false)) await payButton.first().click().catch(() => undefined);
        await this.page.waitForTimeout(300);
      }
      if (!onProvider()) throw new Error(`the payment provider's page was not shown (on ${this.page.url()})`);
    }
    const state = this.page.locator('#nets-state');
    await state.waitFor({ timeout: this.opts.timeoutMs });
    const button = { paid: '#nets-pay', cancelled: '#nets-cancel', declined: '#nets-fail' }[outcome];
    if ((await this.page.locator(button).count()) === 0) {
      throw new Error(`the payment page offers no ${button} (state ${await state.getAttribute('data-state')}${outcome === 'cancelled' ? '; the app sent no cancelUrl' : ''})`);
    }
    await this.page.locator(button).click();
    if (outcome === 'declined') {
      await this.page.locator('#nets-notice').waitFor({ timeout: this.opts.timeoutMs });
      return (await this.page.locator('#nets-state').getAttribute('data-state')) ?? '?';
    }
    const app = this.opts.appBase;
    await this.page.waitForURL((u) => u.toString().startsWith(app), { timeout: this.opts.timeoutMs });
    await this.waitForForm().catch(() => undefined);
    return outcome;
  }

  async clickByName(name: RegExp): Promise<boolean> {
    const b = this.page.getByRole('button', { name });
    if (!(await b.first().isVisible().catch(() => false))) return false;
    await b.first().click();
    return true;
  }

  async selectTab(tabsId: string, tab: number): Promise<void> {
    const tabs = this.comp(tabsId).locator('[role="tab"]');
    if ((await tabs.count()) <= tab) throw new Error(`Tabs ${tabsId} has no tab ${tab}`);
    const t = tabs.nth(tab);
    if ((await t.getAttribute('aria-selected')) !== 'true') await t.click();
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
      let text = value === null ? '' : String(value);
      const num = (hints?.component?.formatting as { number?: { decimalSeparator?: string } } | undefined)?.number;
      // A number typed as the user would: with the field's decimal separator.
      if (num?.decimalSeparator && num.decimalSeparator !== '.' && typeof value === 'number') text = text.replace('.', num.decimalSeparator);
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
      if (value) await input.pressSequentially(isoToDisplayDate(String(value), hints?.component?.format as string | undefined));
      await input.blur();
    } else if (t === 'timepicker') {
      await this.fillTime(id, root, value);
    } else if (t === 'address') {
      const prefix = ADDRESS_INPUT[hints?.bindingKey ?? ''];
      if (!prefix) throw new Error(`${id}: Address has no input for binding ${hints?.bindingKey}`);
      const input = this.page.locator(`#${css(prefix + id)}`);
      if (!(await input.isEditable())) {
        // postPlace is read-only: the frontend looks it up from the zip code.
        return;
      }
      await input.fill(value === null ? '' : String(value));
      await input.blur();
    } else if (t === 'personlookup' || t === 'organisationlookup' || t === 'organizationlookup') {
      await this.lookup(t, id, root, value, hints);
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

  /** TimePicker: one text input (older frontends) gets `HH:mm`; segment inputs (hours, minutes, seconds) get a part each. */
  private async fillTime(id: string, root: Locator, value: Json): Promise<void> {
    const inputs = root.locator('input:not([type=hidden])');
    const n = await inputs.count();
    const text = value === null ? '' : String(value);
    if (n <= 1) {
      const input = n ? inputs.first() : this.page.locator(`#${css(id)}`);
      await input.click();
      await input.press('ControlOrMeta+a');
      await input.press('Backspace');
      if (text) await input.pressSequentially(text);
      await input.blur();
      return;
    }
    // Each segment commits its value when it loses focus; typing a full segment may move focus on by itself, so
    // each one is clicked, cleared, typed and left with Tab.
    const parts = text ? timeParts(text) : [];
    for (let i = 0; i < Math.min(n, Math.max(parts.length, text ? 0 : n)); i++) {
      const seg = inputs.nth(i);
      await seg.click();
      await seg.press('Backspace');
      if (parts[i] !== undefined) await seg.pressSequentially(parts[i], { delay: 50 });
      await this.page.keyboard.press('Tab');
    }
  }

  /**
   * A person or organisation lookup: the key binding (ssn, orgnr) is typed, with the surname for a person (the
   * supplied lastName, else the last word of fullName), and the search button pressed; the frontend then sets the
   * other bindings from the registry. A value for another binding is not entered.
   */
  private async lookup(t: string, id: string, root: Locator, value: Json, hints?: FillHints): Promise<void> {
    const key = t === 'personlookup' ? 'ssn' : 'orgnr';
    if (hints?.bindingKey !== key) return;
    // The component's own buttons: not its help text's (a popover button, the first in the component when it has one).
    const buttons = root.locator('button:not([popovertarget]):not([aria-expanded])');
    if (value === null || value === '') {
      const clear = buttons.last();
      if (await clear.isVisible().catch(() => false)) await clear.click();
      return;
    }
    await this.page.locator(`#${css(id)}_${key}`).fill(String(value));
    if (t === 'personlookup') {
      const s = hints.siblings ?? {};
      const surname = s.lastName ?? (typeof s.fullName === 'string' ? s.fullName.trim().split(/\s+/).pop() : undefined);
      if (!surname) throw new Error(`${id}: a person lookup needs the surname: supply lastName or fullName beside ssn`);
      await this.page.locator(`#${css(id)}_name`).fill(String(surname));
    }
    await buttons.first().click();
    this.lastActivity = Date.now();
    // Found: the key input turns read-only or is replaced by the result; not found: an error is shown and the stored
    // check reports the binding. Either way, wait for the answer.
    await this.page.waitForLoadState('networkidle', { timeout: this.opts.timeoutMs }).catch(() => undefined);
    await this.page
      .waitForFunction((sel) => {
        const el = document.querySelector(sel) as HTMLInputElement | null;
        return !el || el.readOnly || el.disabled;
      }, `[id="${id}_${key}"]`, { timeout: 5000 })
      .catch(() => undefined);
  }

  async upload(componentId: string, files: string[], tags?: (string | undefined)[]): Promise<void> {
    if (tags?.some((x) => x !== undefined)) {
      for (const [i, f] of files.entries()) {
        await this.upload(componentId, [f]);
        if (tags[i] !== undefined) await this.chooseTag(componentId, tags[i]!);
      }
      return;
    }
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

  /** The open edit window of the file just uploaded: choose the tag option, save, and wait for the window to close. */
  private async chooseTag(componentId: string, tag: string): Promise<void> {
    const root = this.comp(componentId);
    const input = root.locator('input[id^="attachment-tag-dropdown-"]').last();
    await input.waitFor({ timeout: this.opts.timeoutMs }).catch(() => {
      throw new Error(`${componentId}: no tag choice was shown after the upload (is it a FileUploadWithTag?)`);
    });
    await input.click();
    const opt = root.locator(`u-option[value="${css(tag)}"], [role="option"][value="${css(tag)}"], [role="option"][data-value="${css(tag)}"]`).first();
    await opt.waitFor({ state: 'attached', timeout: this.opts.timeoutMs }).catch(() => {
      throw new Error(`${componentId}: no tag option with value ${JSON.stringify(tag)}`);
    });
    await opt.click();
    const save = root.locator('button[id^="attachment-save-tag-button-"]').last();
    await save.click();
    this.lastActivity = Date.now();
    await save.waitFor({ state: 'detached', timeout: this.opts.timeoutMs }).catch(() => undefined);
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
