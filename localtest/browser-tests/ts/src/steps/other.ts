import { mkdirSync, writeFileSync } from 'node:fs';
import path from 'node:path';
// action, expect, and the escape hatches fill and click.
import { mergeDocuments, type Json } from '../document.ts';
import { findActionButton, findComponent, tabsAround, type LayoutSet } from '../layout.ts';
import { pdfContains, pdfText } from '../pdf.ts';
import { compareDocuments } from '../compare.ts';
import { registerStep, type Step } from '../registry.ts';
import type { RunContext } from '../context.ts';
import {
  checkStored, checkTexts, currentTask, ensureInstance, fail, storedExpectations, openTask, processState, refreshInstance, requireApi, waitForProcess,
} from './common.ts';

interface ActionStep extends Step {
  task: string;
  action: string;
  outcome?: 'paid' | 'cancelled' | 'declined';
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
    if (s.action === 'pay' && s.outcome) {
      // The payment task: the frontend sends the browser to the payment provider (the stack's Nets Easy fake).
      const inst = await ensureInstance(ctx);
      if (processState(inst) !== s.task) fail(`the process is on ${processState(inst)}, not ${s.task}`);
      const state = await ctx.driver.pay(inst.id, s.task, s.outcome);
      ctx.notes.push(`payment ${state}`);
      if (s.expect?.process) {
        // Paid: the app shows the payment as paid with a next button, which moves the process on (a webhook may have
        // moved it already). Press the button as soon as it shows instead of waiting for the process first.
        const deadline = Date.now() + ctx.timeoutMs;
        let clicked = false;
        while (processState(await refreshInstance(ctx)) === s.task && Date.now() < deadline) {
          if (!clicked && (await ctx.driver.clickByName(/^(neste|next)$/i))) clicked = true;
          else await ctx.page.waitForTimeout(300);
        }
        if (processState(await refreshInstance(ctx)) === s.task && !clicked) fail(`the process stayed on ${s.task} after the payment (${state}), and no next button was shown`);
        ctx.notes.push(`process on ${await waitForProcess(ctx, s.expect.process, s.task)}${clicked ? ' (next pressed)' : ''}`);
      }
      await checkTexts(ctx, s.expect?.text);
      return;
    }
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

interface PaymentExpectation {
  state?: string;
  amount?: number;
  currency?: string;
  orderLines?: Json[];
}

/** The fake's payment for an instance: matched on myReference (the instance guid app-lib sends), the latest one. */
export function paymentFor(payments: { myReference?: string; created?: string }[], instanceGuid: string) {
  const mine = payments.filter((p) => p.myReference === instanceGuid);
  return mine.length ? mine[mine.length - 1] : undefined;
}

interface ExpectStep extends Step {
  process?: string;
  pdf?: { dataTypeId: string; contains?: string[] };
  text?: string[];
  stored?: Record<string, Json>;
  storedExact?: Record<string, Json>;
  attachments?: Record<string, string[]>;
  payment?: PaymentExpectation;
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
      const missing = (s.pdf.contains ?? []).filter((t) => !pdfContains(text, t));
      if (missing.length && ctx.artifactsDir) {
        mkdirSync(ctx.artifactsDir, { recursive: true });
        writeFileSync(path.join(ctx.artifactsDir, `${s.pdf.dataTypeId}.pdf`), bytes);
        ctx.notes.push(`PDF kept as ${path.join(ctx.artifactsDir, `${s.pdf.dataTypeId}.pdf`)}`);
      }
      if (missing.length) fail(`the PDF lacks ${JSON.stringify(missing)}; its text starts ${JSON.stringify(flat.slice(0, 300))}`);
      ctx.notes.push(`PDF ${el.id}, ${flat.length} characters of text`);
    }
    if (s.payment) {
      const guid = ctx.instance.id.split('/')[1];
      const r = await fetch(`${ctx.origin}/localtest/api/nets/payments`, { headers: { Accept: 'application/json' } });
      if (!r.ok) fail(`the payment fake answered ${r.status} (is the front door's Nets Easy fake there?)`);
      const all = (await r.json()) as (Record<string, Json> & { myReference?: string })[];
      const p = paymentFor(all, guid) as Record<string, Json> | undefined;
      if (!p) fail(`no payment with myReference ${guid} at the payment fake (${all.length} payment(s) there)`);
      const problems: string[] = [];
      if (s.payment.state !== undefined && p.state !== s.payment.state) problems.push(`state ${JSON.stringify(p.state)}, expected ${JSON.stringify(s.payment.state)}`);
      if (s.payment.amount !== undefined && p.amount !== s.payment.amount) problems.push(`amount ${p.amount}, expected ${s.payment.amount}`);
      if (s.payment.currency !== undefined && p.currency !== s.payment.currency) problems.push(`currency ${JSON.stringify(p.currency)}, expected ${JSON.stringify(s.payment.currency)}`);
      if (s.payment.orderLines) for (const m of compareDocuments(s.payment.orderLines, p.orderLines)) problems.push(`orderLines${m.path.startsWith('[') ? '' : '.'}${m.path}: ${m.reason}`);
      if (problems.length) fail(`payment ${p.paymentId}: ${problems.join('; ')}`);
      ctx.notes.push(`payment ${p.paymentId} ${p.state}`);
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
