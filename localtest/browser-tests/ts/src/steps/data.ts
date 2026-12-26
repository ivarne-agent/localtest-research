// The data step: supply documents and files for a task's data types, check what was stored and shown, maybe submit.
import path from 'node:path';
import { isFormDataType } from '../app.ts';
import type { RunContext } from '../context.ts';
import { mergeDocuments, type Json } from '../document.ts';
import { findAttachmentComponent, findSubmitButton, indexedId, type LayoutSet } from '../layout.ts';
import { planFill, type FillOp } from '../plan.ts';
import { registerStep, type Step } from '../registry.ts';
import {
  checkStored, checkTexts, checkValidation, fail, loadDocument, storedExpectations, openTask, processState, refreshInstance, waitForProcess,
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

function markUnfilled(ctx: RunContext, dt: string, p: string, why: string): void {
  if (!ctx.unfilled.has(dt)) ctx.unfilled.set(dt, new Map());
  ctx.unfilled.get(dt)!.set(p, why);
}

async function fillOne(ctx: RunContext, task: string, set: LayoutSet, dt: string, op: FillOp): Promise<void> {
  for (const c of op.candidates) {
    await ctx.driver.gotoPage(task, c.page);
    let rowsOk = true;
    for (let k = 0; k < c.groups.length; k++) {
      const outer = op.rows.slice(0, k);
      const child = k === c.groups.length - 1 ? c.componentId : c.groups[k + 1].groupId;
      const childIndexed = indexedId(child, op.rows.slice(0, k + 1));
      const groupIndexed = indexedId(c.groups[k].groupId, outer);
      if (!(await ctx.driver.isVisible(groupIndexed))) {
        rowsOk = false;
        break;
      }
      await ctx.driver.ensureRow(c.groups[k].groupId, outer, op.rows[k], childIndexed);
    }
    if (!rowsOk) continue;
    const id = indexedId(c.componentId, op.rows);
    if (!(await ctx.driver.isVisible(id))) continue;
    const def = set.pages[c.pageIndex].components[c.componentIndex];
    await ctx.driver.fill(c.componentType, id, op.value, { component: def });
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
      if (Array.isArray(value) && value.every((v) => typeof v === 'string') && !isFormDataType(meta)) {
        const comp = findAttachmentComponent(set, dt);
        if (!comp) fail(`no upload component for attachment data type ${dt} in task ${s.task}`);
        await ctx.driver.gotoPage(s.task, comp.page);
        const files = (value as string[]).map((f) => path.resolve(ctx.testDir, f));
        await ctx.driver.upload(comp.componentId, files);
        ctx.uploaded.set(dt, [...(ctx.uploaded.get(dt) ?? []), ...files.map((f) => path.basename(f))]);
        continue;
      }
      if (!isFormDataType(meta)) fail(`${dt} is an attachment data type: give it a list of files`);
      const doc = loadDocument(ctx, value);
      ctx.supplied.set(dt, mergeDocuments(ctx.supplied.get(dt), doc));
      touched.set(dt, ctx.supplied.get(dt)!);
      const plan = planFill(set, dt, doc);
      for (const u of plan.unfillable) {
        markUnfilled(ctx, dt, u.path, `no visible component for ${u.path} (${u.reason})`);
        ctx.notes.push(`not filled: ${dt}.${u.path} (${u.reason})`);
      }
      for (const op of plan.ops) await fillOne(ctx, s.task, set, dt, op);
    }
    await ctx.driver.closeRows();
    await ctx.driver.waitForSaved();

    const expected = new Map(touched);
    const explicit = storedExpectations(ctx, s.expect?.stored, s.expect?.storedExact);
    for (const [dt, doc] of explicit.docs) expected.set(dt, doc);
    await checkStored(ctx, expected, explicit.exact);

    const submitButton = () => {
      const b = findSubmitButton(set);
      if (!b) fail(`no submit button (a Button component) in task ${s.task}`);
      return b;
    };

    if (s.expect?.cannotSubmit) {
      const b = submitButton();
      await ctx.driver.gotoPage(s.task, b.page);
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
      const b = submitButton();
      await ctx.driver.gotoPage(s.task, b.page);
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
