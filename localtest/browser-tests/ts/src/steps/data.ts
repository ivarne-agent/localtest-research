// The data step: supply documents and files for a task's data types, check what was stored and shown, maybe submit.
import path from 'node:path';
import { isFormDataType } from '../app.ts';
import type { RunContext } from '../context.ts';
import { getPath, isObject, mergeDocuments, withoutPath, type Json } from '../document.ts';
import { bindingTargets, findAttachmentComponent, findSubmitButtons, indexedId, resolveGroup, type LayoutSet } from '../layout.ts';
import { planFill, type FillOp } from '../plan.ts';
import { registerStep, type Step } from '../registry.ts';
import {
  checkStored, checkTexts, checkValidation, fail, gotoShownPage, loadDocument, openRows, storedExpectations, openTask, processState, refreshInstance, waitForProcess,
} from './common.ts';

interface DataStep extends Step {
  task: string;
  data: Record<string, Json>;
  submit?: boolean;
  expect?: {
    validation?: Record<string, Record<string, string | string[]> | string | string[]>;
    cannotSubmit?: boolean;
    stored?: Record<string, Json>;
    storedExact?: Record<string, Json>;
    text?: string[];
    process?: string;
  };
}

/** A field without indices → its path in the given rows: `a.list.x` in rows [2] of group `a.list` → `a.list[2].x`. */
function withRows(field: string, groupFields: string[], rows: number[]): string {
  let out = field;
  groupFields.forEach((g, k) => {
    if (rows[k] !== undefined && (out === g || out.startsWith(`${g}.`))) out = `${g}[${rows[k]}]${out.slice(g.length)}`;
  });
  return out;
}

interface FileItem {
  file: string;
  tag?: string;
}

function isFileList(v: Json): v is (string | { file: string; tag?: string })[] {
  return Array.isArray(v) && v.every((x) => typeof x === 'string' || (isObject(x) && typeof x.file === 'string'));
}

async function visibleSoon(ctx: RunContext, id: string, ms = 3000): Promise<boolean> {
  const deadline = Date.now() + ms;
  do {
    if (await ctx.driver.isVisible(id)) return true;
    await ctx.page.waitForTimeout(200);
  } while (Date.now() < deadline);
  return false;
}

function markUnfilled(ctx: RunContext, dt: string, p: string, why: string): void {
  if (!ctx.unfilled.has(dt)) ctx.unfilled.set(dt, new Map());
  ctx.unfilled.get(dt)!.set(p, why);
}

async function fillOne(ctx: RunContext, task: string, set: LayoutSet, dt: string, op: FillOp): Promise<void> {
  for (const c of op.candidates) {
    if (!(await gotoShownPage(ctx, task, c.page))) continue;
    for (const tab of c.tabs ?? []) if (await ctx.driver.isVisible(tab.tabsId)) await ctx.driver.selectTab(tab.tabsId, tab.tab);
    if (!(await openRows(ctx, c, op.rows))) continue;
    const id = indexedId(c.componentId, op.rows);
    // A component shown by an expression over a value just entered appears after the frontend re-evaluates; give it time.
    if (!(await visibleSoon(ctx, id))) continue;
    const def = set.pages[c.pageIndex].components[c.componentIndex];
    // The supplied values of the component's other bindings, at the same rows (a person lookup needs the surname).
    const siblings: Record<string, Json | undefined> = {};
    for (const b of bindingTargets(def, set.defaultDataType)) {
      if (b.key === c.bindingKey || b.dataType !== dt) continue;
      siblings[b.key] = getPath(ctx.supplied.get(dt), withRows(b.field, c.groups.map((g) => g.field), op.rows));
    }
    await ctx.driver.fill(c.componentType, id, op.value, { component: def, bindingKey: c.bindingKey, siblings });
    ctx.unfilled.get(dt)?.delete(op.path);
    return;
  }
  const tried = op.candidates.map((c) => indexedId(c.componentId, op.rows)).join(', ');
  markUnfilled(ctx, dt, op.path, `no visible component for ${op.path} (tried ${tried})`);
  ctx.notes.push(`not filled: ${dt}.${op.path} (no visible component)`);
}

registerStep<DataStep>({
  type: 'data',
  describe: (s) => `${s.task}: ${Object.keys(s.data).join(', ')}${s.submit ? ', submit' : ''}${s.expect?.cannotSubmit ? ', cannot submit' : ''}`,
  async run(s, ctx) {
    await openTask(ctx, s.task);
    const set = await ctx.model.layoutSet(s.task);
    const touched = new Map<string, Json>();

    for (const [dt, value] of Object.entries(s.data)) {
      const meta = await ctx.model.dataType(dt);
      if (isFileList(value) && !isFormDataType(meta)) {
        const comp = findAttachmentComponent(set, dt);
        if (!comp) fail(`no upload component for attachment data type ${dt} in task ${s.task}`);
        await ctx.driver.gotoPage(s.task, comp.page);
        const items: FileItem[] = value.map((x) => (typeof x === 'string' ? { file: x } : (x as unknown as FileItem)));
        const files = items.map((x) => path.resolve(ctx.testDir, x.file));
        const tags = items.map((x) => x.tag);
        await ctx.driver.upload(comp.componentId, files, tags.some((x) => x !== undefined) ? tags : undefined);
        for (const x of items) {
          if (x.tag !== undefined) ctx.uploadedTags.set(dt, [...(ctx.uploadedTags.get(dt) ?? []), { name: path.basename(x.file), tag: x.tag }]);
        }
        ctx.uploaded.set(dt, [...(ctx.uploaded.get(dt) ?? []), ...files.map((f) => path.basename(f))]);
        continue;
      }
      if (!isFormDataType(meta)) fail(`${dt} is an attachment data type: give it a list of files`);
      const doc = loadDocument(ctx, value);
      const plan = planFill(set, dt, doc);
      const before = ctx.supplied.get(dt);
      let merged: Json | undefined = mergeDocuments(before, doc);
      // A deleted row the steps never supplied (the app made it): what the list holds afterwards is not known from
      // the supplied documents, so the list is no longer part of them.
      for (const d of plan.deletions) {
        const list = getPath(before, d.path);
        if (d.row !== undefined && !(Array.isArray(list) && d.row < list.length)) merged = withoutPath(merged, d.path);
      }
      ctx.supplied.set(dt, merged ?? {});
      touched.set(dt, ctx.supplied.get(dt)!);
      for (const u of plan.unfillable) {
        markUnfilled(ctx, dt, u.path, `no visible component for ${u.path} (${u.reason})`);
        ctx.notes.push(`not filled: ${dt}.${u.path} (${u.reason})`);
      }
      for (const op of plan.ops) await fillOne(ctx, s.task, set, dt, op);
      // Rows are deleted after the fills, highest index first, so the patch's indices (rows before it) stay right.
      for (const d of plan.deletions) {
        const group = resolveGroup(set, dt, d.field).find((g) => g.groups.length === d.outer.length);
        if (!group) fail(`${dt}: ${d.path}${d.row === undefined ? '' : `[${d.row}]`}: no repeating group is bound to ${d.field}; cannot delete rows`);
        await ctx.driver.gotoPage(s.task, group.page);
        const gid = indexedId(group.componentId, d.outer);
        if (!(await ctx.driver.isVisible(gid))) fail(`${dt}: ${d.path}: the repeating group ${gid} is not visible; cannot delete rows`);
        await ctx.driver.deleteRow(group.componentId, d.outer, d.row);
        ctx.notes.push(`deleted ${d.row === undefined ? 'every row of' : `row ${d.row} of`} ${d.path}`);
      }
    }
    await ctx.driver.closeRows();
    await ctx.driver.waitForSaved();

    const expected = new Map(touched);
    const explicit = storedExpectations(ctx, s.expect?.stored, s.expect?.storedExact);
    for (const [dt, doc] of explicit.docs) expected.set(dt, doc);
    await checkStored(ctx, expected, explicit.exact);
    // An explicit expectation is what is stored now: later steps compare against it (a value the backend changed).
    for (const [dt, doc] of explicit.docs) ctx.supplied.set(dt, mergeDocuments(ctx.supplied.get(dt), doc));

    // The last submit button on a page the frontend shows (a page can be hidden by an expression).
    const submitButton = async () => {
      const all = findSubmitButtons(set);
      if (!all.length) fail(`no submit button (a Button, or an ActionButton for confirm or sign) in task ${s.task}`);
      for (const b of all) if ((await gotoShownPage(ctx, s.task, b.page)) && (await ctx.driver.isVisible(b.componentId))) return b;
      return fail(`no submit button is shown in task ${s.task} (tried ${all.map((b) => `${b.componentId} on ${b.page}`).join(', ')})`);
    };

    if (s.expect?.cannotSubmit) {
      const b = await submitButton();
      await ctx.driver.click(b.componentId);
      const deadline = Date.now() + ctx.timeoutMs;
      let report = await ctx.driver.errorReport();
      while (!report && Date.now() < deadline) {
        await ctx.page.waitForTimeout(250);
        report = await ctx.driver.errorReport();
      }
      const state = processState(await refreshInstance(ctx));
      if (state !== s.task) fail(`submit was expected to fail, but the process moved to ${state}`);
      if (!report) fail('submit was expected to fail with errors, but no error report was shown');
      ctx.notes.push(`submit refused, ${report.length} error(s) reported`);
      if (s.expect.validation) await checkValidation(ctx, s.task, set, s.expect.validation, report);
    } else if (s.expect?.validation) {
      await checkValidation(ctx, s.task, set, s.expect.validation, null);
    }

    await checkTexts(ctx, s.expect?.text, set, s.task);

    if (s.submit) {
      const b = await submitButton();
      await ctx.driver.click(b.componentId);
      try {
        const state = await waitForProcess(ctx, s.expect?.process, s.task);
        ctx.notes.push(`process on ${state}`);
      } catch (e) {
        const report = await ctx.driver.errorReport();
        if (report) fail(`submit failed with errors: ${report.map((r) => r.message).join('; ')}`);
        throw e;
      }
    } else if (s.expect?.process) {
      await waitForProcess(ctx, s.expect.process, s.task);
    }
  },
});
