import { mkdirSync, writeFileSync } from 'node:fs';
import path from 'node:path';
// action, expect, and the escape hatches fill and click.
import { mergeDocuments, type Json } from '../document.ts';
import { findActionButton, findComponent, tabsAround, type LayoutSet } from '../layout.ts';
import { pdfText } from '../pdf.ts';
import { registerStep, type Step } from '../registry.ts';
import type { RunContext } from '../context.ts';
import {
  checkStored, checkTexts, currentTask, fail, storedExpectations, openTask, processState, refreshInstance, requireApi, waitForProcess,
} from './common.ts';

interface ActionStep extends Step {
  task: string;
  action: string;
  expect?: { process?: string; text?: string[] };
}

async function layoutSetOrNone(ctx: RunContext, task: string): Promise<LayoutSet | undefined> {
  try {
    return await ctx.model.layoutSet(task);
  } catch {
    return undefined;
  }
}

registerStep<ActionStep>({
  type: 'action',
  describe: (s) => `${s.task}: ${s.action}`,
  async run(s, ctx) {
    await openTask(ctx, s.task);
    const set = await layoutSetOrNone(ctx, s.task);
    const button = set && findActionButton(set, s.action);
    if (button) {
      await ctx.driver.gotoPage(s.task, button.page);
      for (const tab of tabsAround(set!, button.componentId)) await ctx.driver.selectTab(tab.tabsId, tab.tab);
      await ctx.driver.click(button.componentId);
    } else if (!(await ctx.driver.clickDefaultAction(s.action))) {
      fail(`no button performs ${s.action} in task ${s.task} (an ActionButton, a CustomButton with that action, or the default confirm page)`);
    }
    if (s.expect?.process) ctx.notes.push(`process on ${await waitForProcess(ctx, s.expect.process, s.task)}`);
    await checkTexts(ctx, s.expect?.text);
  },
});

interface ExpectStep extends Step {
  process?: string;
  pdf?: { dataTypeId: string; contains?: string[] };
  text?: string[];
  stored?: Record<string, Json>;
  storedExact?: Record<string, Json>;
  attachments?: Record<string, string[]>;
}

registerStep<ExpectStep>({
  type: 'expect',
  describe: (s) => Object.keys(s).filter((k) => k !== 'type' && k !== 'comment').join(', '),
  async run(s, ctx) {
    requireApi(ctx);
    if (!ctx.instance) fail('no instance yet');
    if (s.process) {
      const state = processState(await refreshInstance(ctx));
      if (state !== s.process) await waitForProcess(ctx, s.process, state);
    }
    if (s.stored || s.storedExact) {
      const { docs, exact } = storedExpectations(ctx, s.stored, s.storedExact);
      await checkStored(ctx, docs, exact);
      // What is stored now: later data steps compare against it.
      for (const [dt, doc] of docs) if (ctx.supplied.has(dt)) ctx.supplied.set(dt, mergeDocuments(ctx.supplied.get(dt), doc));
    }
    for (const [dt, names] of Object.entries(s.attachments ?? {})) {
      const stored = (await refreshInstance(ctx)).data.filter((d) => d.dataType === dt).map((d) => d.filename ?? '');
      if ([...stored].sort().join('\n') !== [...names].sort().join('\n')) fail(`${dt}: expected attachments ${JSON.stringify(names)}, stored ${JSON.stringify(stored)}`);
    }
    if (s.pdf) {
      const deadline = Date.now() + ctx.timeoutMs;
      let el;
      while (!(el = (await refreshInstance(ctx)).data.find((d) => d.dataType === s.pdf!.dataTypeId)) && Date.now() < deadline) {
        await new Promise((r) => setTimeout(r, 500));
      }
      if (!el) fail(`no ${s.pdf.dataTypeId} data element on the instance`);
      const bytes = await ctx.api!.dataBytes(ctx.instance.id, el.id);
      const text = await pdfText(bytes);
      const flat = text.replace(/\s+/g, ' ');
      const missing = (s.pdf.contains ?? []).filter((t) => !flat.includes(t.replace(/\s+/g, ' ')));
      if (missing.length && ctx.artifactsDir) {
        mkdirSync(ctx.artifactsDir, { recursive: true });
        writeFileSync(path.join(ctx.artifactsDir, `${s.pdf.dataTypeId}.pdf`), bytes);
        ctx.notes.push(`PDF kept as ${path.join(ctx.artifactsDir, `${s.pdf.dataTypeId}.pdf`)}`);
      }
      if (missing.length) fail(`the PDF lacks ${JSON.stringify(missing)}; its text starts ${JSON.stringify(flat.slice(0, 300))}`);
      ctx.notes.push(`PDF ${el.id}, ${flat.length} characters of text`);
    }
    await checkTexts(ctx, s.text);
  },
});

interface FillStep extends Step {
  task?: string;
  component: string;
  value: Json;
}

async function locate(ctx: RunContext, task: string | undefined, component: string) {
  const t = await currentTask(ctx, task);
  await openTask(ctx, t);
  const set = await ctx.model.layoutSet(t);
  const placed = findComponent(set, component);
  if (!placed) fail(`no component ${component} in the layouts of ${t}`);
  await ctx.driver.gotoPage(t, placed.page);
  for (const tab of tabsAround(set, component.replace(/(-\d+)+$/, ''))) await ctx.driver.selectTab(tab.tabsId, tab.tab);
  if (!(await ctx.driver.isVisible(component))) fail(`component ${component} is not visible on page ${placed.page}`);
  const def = set.pages[placed.pageIndex].components.find((c) => c.id === component.replace(/(-\d+)+$/, '') || c.id === component);
  return { task: t, placed, def };
}

registerStep<FillStep>({
  type: 'fill',
  describe: (s) => `${s.component} = ${JSON.stringify(s.value)}`,
  async run(s, ctx) {
    const { placed, def } = await locate(ctx, s.task, s.component);
    await ctx.driver.fill(placed.componentType, s.component, s.value, { component: def });
    await ctx.driver.waitForSaved();
  },
});

interface ClickStep extends Step {
  task?: string;
  component: string;
  expect?: { process?: string; text?: string[] };
}

registerStep<ClickStep>({
  type: 'click',
  describe: (s) => s.component,
  async run(s, ctx) {
    const { task } = await locate(ctx, s.task, s.component);
    await ctx.driver.click(s.component);
    if (s.expect?.process) await waitForProcess(ctx, s.expect.process, task);
    await checkTexts(ctx, s.expect?.text);
  },
});
