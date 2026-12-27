// What several step types share: the instance, the task, documents, stored data, validation and texts.
import { readFileSync } from 'node:fs';
import path from 'node:path';
import { HttpError, type Instance } from '../api.ts';
import { isFormDataType } from '../app.ts';
import { compareDocuments, compareDocumentsExact } from '../compare.ts';
import { StepFailure, type RunContext } from '../context.ts';
import { stripIndices, type Json } from '../document.ts';
import { bindingTargets, findAttachmentComponent, indexedId, resolveField, resolveGroup, type Candidate, type LayoutSet } from '../layout.ts';
import { errorPathListed } from '../validation.ts';
import { explainForbidden } from '../diagnose.ts';
import { PageHidden } from '../drivers/driver.ts';
import { xmlToJson } from '../xml.ts';

/** Go to a page of the task; false when the frontend does not show it (hidden), so its components are not visible. */
export async function gotoShownPage(ctx: RunContext, task: string, pageId: string): Promise<boolean> {
  try {
    await ctx.driver.gotoPage(task, pageId);
    return true;
  } catch (e) {
    if (e instanceof PageHidden) return false;
    throw e;
  }
}

export function fail(msg: string): never {
  throw new StepFailure(msg);
}

export function requireApi(ctx: RunContext) {
  if (!ctx.api || !ctx.user) fail('no user is signed in; add a signIn step first');
  return ctx.api;
}

export async function createInstance(ctx: RunContext): Promise<Instance> {
  const api = requireApi(ctx);
  const user = ctx.user!;
  try {
    ctx.instance = await api.createInstance(user.partyId);
  } catch (e) {
    if (!(e instanceof HttpError) || e.status !== 403) throw e;
    const why = await explainForbidden(ctx.origin, ctx.appId, user.userId, user.partyId, user.authenticationLevel);
    fail(`${e.message}\n${why.map((l) => `  ${l}`).join('\n')}`);
  }
  ctx.supplied.clear();
  ctx.uploaded.clear();
  ctx.uploadedTags.clear();
  ctx.unfilled.clear();
  ctx.notes.push(`instance ${ctx.instance.id}`);
  return ctx.instance;
}

export async function ensureInstance(ctx: RunContext): Promise<Instance> {
  if (!ctx.instance) await createInstance(ctx);
  return refreshInstance(ctx);
}

export async function refreshInstance(ctx: RunContext): Promise<Instance> {
  ctx.instance = await requireApi(ctx).instance(ctx.instance!.id);
  return ctx.instance;
}

export function processState(i: Instance): string {
  if (i.process?.ended) return 'ended';
  return i.process?.currentTask?.elementId ?? 'not started';
}

/** The process must be on `task`; then the frontend shows the instance there. */
export async function openTask(ctx: RunContext, task: string): Promise<void> {
  const inst = await ensureInstance(ctx);
  const state = processState(inst);
  if (state !== task) fail(`the process is on ${state}, not ${task}`);
  const url = ctx.page.url();
  if (!url.includes(`/instance/${inst.id}/${task}`)) await ctx.driver.openInstance(inst.id, task);
}

/** The task the process is on now, for steps where `task` is optional. */
export async function currentTask(ctx: RunContext, task?: string): Promise<string> {
  if (task) return task;
  const s = processState(await ensureInstance(ctx));
  if (s === 'ended' || s === 'not started') fail(`the process has no current task (${s})`);
  return s;
}

export async function waitForProcess(ctx: RunContext, want: string | undefined, from: string): Promise<string> {
  const deadline = Date.now() + ctx.timeoutMs;
  let state = from;
  while (Date.now() < deadline) {
    state = processState(await refreshInstance(ctx));
    if (want ? state === want : state !== from) return state;
    await new Promise((r) => setTimeout(r, 500));
  }
  return fail(want ? `expected the process ${want === 'ended' ? 'to end' : `on ${want}`}, it is on ${state}` : `the process stayed on ${from}`);
}

/** A document given inline or as a path to an XML or JSON file beside the test. */
export function loadDocument(ctx: RunContext, v: Json): Json {
  if (typeof v !== 'string') return v;
  const file = path.resolve(ctx.testDir, v);
  const text = readFileSync(file, 'utf8');
  if (/\.xml$/i.test(file)) return xmlToJson(text).value;
  return JSON.parse(text) as Json;
}

function normaliseText(s: string): string {
  return s.replace(/\s+/g, ' ').trim();
}

export function messageMatches(expected: string, shown: string): boolean {
  return normaliseText(shown).includes(normaliseText(expected));
}

async function storedDocument(ctx: RunContext, dataType: string): Promise<Json | undefined> {
  const inst = await refreshInstance(ctx);
  const el = inst.data.find((d) => d.dataType === dataType);
  if (!el) return undefined;
  return (await ctx.api!.dataJson(inst.id, el.id)) as Json;
}

/**
 * The stored document of each data type must hold what was supplied (or the explicit expectation). Polls until it does
 * or the timeout passes, since the frontend saves in the background and the backend may calculate after a save.
 */
export async function checkStored(ctx: RunContext, expected: Map<string, Json>, exact: Set<string> = new Set()): Promise<void> {
  const deadline = Date.now() + ctx.timeoutMs;
  let problems: string[] = [];
  do {
    problems = [];
    for (const [dt, doc] of expected) {
      const meta = await ctx.model.dataType(dt);
      if (!isFormDataType(meta)) continue;
      const stored = await storedDocument(ctx, dt);
      if (stored === undefined) {
        problems.push(`${dt}: no data element of this type on the instance`);
        continue;
      }
      for (const m of (exact.has(dt) ? compareDocumentsExact : compareDocuments)(doc, stored)) {
        const unfilled = ctx.unfilled.get(dt)?.get(m.path);
        problems.push(unfilled ? `${dt}: ${unfilled}; stored ${JSON.stringify(m.actual ?? null)}` : m.expected === undefined && m.reason.startsWith('unexpected') ? `${dt}: ${m.reason}` : `${dt}: ${m.path}: ${m.reason}`);
      }
    }
    for (const [dt, names] of ctx.uploaded) {
      const stored = (await refreshInstance(ctx)).data.filter((d) => d.dataType === dt).map((d) => d.filename ?? '');
      const a = [...stored].sort().join(', '), b = [...names].sort().join(', ');
      if (a !== b) problems.push(`${dt}: expected attachments [${b}], stored [${a}]`);
      const elements = (await refreshInstance(ctx)).data.filter((d) => d.dataType === dt);
      for (const { name, tag } of ctx.uploadedTags.get(dt) ?? []) {
        const withName = elements.filter((d) => d.filename === name);
        if (withName.length && !withName.some((d) => (d.tags ?? []).includes(tag))) {
          problems.push(`${dt}: ${name}: expected tag ${JSON.stringify(tag)}, stored ${JSON.stringify(withName.map((d) => d.tags ?? []))}`);
        }
      }
    }
    if (problems.length === 0) return;
    await new Promise((r) => setTimeout(r, 500));
  } while (Date.now() < deadline);
  fail(`stored data differs:\n      ${problems.join('\n      ')}`);
}

export async function checkTexts(ctx: RunContext, texts: string[] | undefined, set?: LayoutSet, task?: string): Promise<void> {
  for (const t of texts ?? []) {
    if (await ctx.driver.hasText(t)) continue;
    let found = false;
    if (set && task) {
      for (const p of set.pages) {
        if (!(await gotoShownPage(ctx, task, p.id))) continue;
        if (await ctx.driver.hasText(t)) {
          found = true;
          break;
        }
      }
    }
    if (!found) fail(`text not shown: ${JSON.stringify(t)}`);
  }
}

/**
 * Open the rows of the repeating groups around a candidate (row indices outermost first); false when a group is not
 * visible. Rows that do not exist yet are added (the row after the last), as for filling.
 */
/** Whether the component is visible, or turns visible within `ms` (shown by an expression over a value just entered). */
export async function visibleSoon(ctx: RunContext, id: string, ms = 3000): Promise<boolean> {
  const deadline = Date.now() + ms;
  do {
    if (await ctx.driver.isVisible(id)) return true;
    await ctx.page.waitForTimeout(200);
  } while (Date.now() < deadline);
  return false;
}

export async function openRows(ctx: RunContext, c: Candidate, rows: number[]): Promise<boolean> {
  for (let k = 0; k < c.groups.length; k++) {
    const outer = rows.slice(0, k);
    const child = k === c.groups.length - 1 ? c.componentId : c.groups[k + 1].groupId;
    const childIndexed = indexedId(child, rows.slice(0, k + 1));
    // A group shown by an expression over a value just entered (a checkbox above it) appears after re-evaluation.
    if (!(await visibleSoon(ctx, indexedId(c.groups[k].groupId, outer)))) return false;
    await ctx.driver.ensureRow(c.groups[k].groupId, outer, rows[k], childIndexed);
  }
  return true;
}

interface ShownError {
  dataType?: string;
  path?: string;
  message: string;
  source: string;
  /** From the error report: a path without row indices may stand for the field in any row. */
  rowless?: boolean;
}

/** The components (indexed ids) bound to a path with indices, and the row indices that make the ids. */
function componentsFor(set: LayoutSet, dataType: string, p: string) {
  const rows = [...p.matchAll(/\[(\d+)\]/g)].map((m) => Number(m[1]));
  // A path can be a repeating group's list itself (a min/max rows error, say): its group shows those messages.
  return [...resolveField(set, dataType, stripIndices(p)), ...resolveGroup(set, dataType, stripIndices(p))]
    .filter((c) => c.groups.length === rows.length)
    .map((c) => ({ ...c, indexed: indexedId(c.componentId, rows) }));
}

/** A component id from the error report (maybe indexed) → the data model paths it is bound to. */
function pathsForComponent(set: LayoutSet, id: string): { dataType?: string; path: string }[] {
  for (const page of set.pages) {
    for (const c of page.components) {
      if (id !== c.id && !id.startsWith(`${c.id}-`)) continue;
      const rest = id.slice(c.id.length);
      if (rest && !/^(-\d+)+$/.test(rest)) continue;
      const rows = rest ? rest.slice(1).split('-').map(Number) : [];
      return bindingTargets(c, set.defaultDataType).map((b) => {
        let i = 0;
        // Put the row indices on the list segments, outermost first: a binding a.b.c in rows [1] of group a.b → a.b[1].c.
        const parts = b.field.split('.');
        const groups = componentsFor(set, b.dataType ?? '', b.field)[0]?.groups ?? [];
        const withIdx = parts.map((seg, k) => {
          const prefix = parts.slice(0, k + 1).join('.');
          return groups.some((g) => g.field === prefix) && i < rows.length ? `${seg}[${rows[i++]}]` : seg;
        });
        return { dataType: b.dataType, path: withIdx.join('.') };
      });
    }
  }
  return [];
}

/**
 * Every expected message must be shown at a component bound to its path; every error (backend validation, or an
 * error report entry) must be at a path the expectation lists. `{}` therefore means no errors.
 */
export async function checkValidation(
  ctx: RunContext,
  task: string,
  set: LayoutSet,
  expected: Record<string, Record<string, string | string[]> | string | string[]>,
  report: { message: string; componentId?: string }[] | null,
): Promise<void> {
  const problems: string[] = [];
  const listed = new Set<string>();
  const listedUploads = new Map<string, string>();
  let issuesCache: { dataType?: string; field?: string; message: string }[] | undefined;
  const backendIssues = async () => {
    if (!issuesCache) {
      const inst = await refreshInstance(ctx);
      issuesCache = (await ctx.api!.validate(inst.id))
        .filter((i) => i.severity === 1)
        .map((i) => ({ dataType: inst.data.find((d) => d.id === i.dataElementId)?.dataType, field: i.field ?? undefined, message: i.description || i.customTextKey || i.code || '?' }));
    }
    return issuesCache;
  };
  const taskWant = expected.$task === undefined ? undefined : Array.isArray(expected.$task) ? expected.$task : [expected.$task as string];
  for (const [dt, fields] of Object.entries(expected)) {
    if (dt === '$task') continue;
    if (typeof fields === 'string' || Array.isArray(fields)) {
      // An attachment data type: the messages at its upload component.
      const comp = findAttachmentComponent(set, dt);
      if (!comp) {
        problems.push(`${dt}: no upload component for this data type in ${task}`);
        continue;
      }
      listedUploads.set(comp.componentId, dt);
      await ctx.driver.gotoPage(task, comp.page);
      const shown = [...(await ctx.driver.componentMessages(comp.componentId)), ...(report ?? []).filter((r) => r.componentId === comp.componentId).map((r) => r.message)];
      for (const w of Array.isArray(fields) ? fields : [fields]) {
        if (!shown.some((x) => messageMatches(w, x))) problems.push(`${dt}: expected ${JSON.stringify(w)}, shown ${JSON.stringify(shown)}`);
      }
      continue;
    }
    for (const [p, msgs] of Object.entries(fields)) {
      listed.add(`${dt}:${p}`);
      const want = Array.isArray(msgs) ? msgs : [msgs];
      const comps = componentsFor(set, dt, p);
      const shown: string[] = [];
      let visible = false;
      for (const c of comps) {
        if (!(await gotoShownPage(ctx, task, c.page))) continue;
        // A field in a closed repeating-group row shows its message only when the row is open; open it.
        if (!(await ctx.driver.isVisible(c.indexed)) && c.groups.length) {
          const rows = [...p.matchAll(/\[(\d+)\]/g)].map((m) => Number(m[1]));
          await openRows(ctx, c, rows).catch(() => false);
        }
        // The error report names a field of a closed row by the component's id without the row.
        for (const r of report ?? []) if (r.componentId === c.indexed || (c.groups.length && r.componentId === c.componentId)) shown.push(r.message);
        if (!(await ctx.driver.isVisible(c.indexed))) continue;
        visible = true;
        shown.push(...(await ctx.driver.componentMessages(c.indexed)));
      }
      if (!visible && shown.length) visible = true;
      if (!visible) {
        // No component of this task shows the field (a subform's data element, a field without a component): the
        // backend's validation result is what a user is told, so match against it.
        const backend = (await backendIssues()).filter((i) => i.dataType === dt && i.field === p).map((i) => i.message);
        if (backend.length) {
          for (const w of want) if (!backend.some((s) => messageMatches(w, s))) problems.push(`${dt}: ${p}: expected ${JSON.stringify(w)}, the backend reports ${JSON.stringify(backend)}`);
          continue;
        }
        problems.push(`${dt}: ${p}: no visible component shows validation for this field, and the backend reports none there`);
        continue;
      }
      for (const w of want) {
        if (!shown.some((s) => messageMatches(w, s))) {
          problems.push(`${dt}: ${p}: expected ${JSON.stringify(w)}, shown ${JSON.stringify(shown)}`);
        }
      }
    }
  }
  const errors: ShownError[] = [];
  const inst = await refreshInstance(ctx);
  for (const issue of await ctx.api!.validate(inst.id)) {
    if (issue.severity !== 1) continue;
    const dt = inst.data.find((d) => d.id === issue.dataElementId)?.dataType;
    if (dt && [...listedUploads.values()].includes(dt)) continue;
    errors.push({ dataType: dt, path: issue.field ?? undefined, message: issue.description || issue.customTextKey || issue.code || '?', source: `backend ${issue.source ?? ''}`.trim() });
  }
  for (const r of report ?? []) {
    if (r.componentId && listedUploads.has(r.componentId)) continue;
    const paths = r.componentId ? pathsForComponent(set, r.componentId) : [];
    if (paths.length === 0) errors.push({ message: r.message, source: 'error report' });
    else if (!paths.some((p) => errorPathListed(listed, p.dataType, p.path, true))) errors.push({ ...paths[0], message: r.message, source: 'error report', rowless: true });
  }
  // Errors not at a field: expected under $task.
  const noField = errors.filter((e) => !(e.dataType && e.path));
  for (const w of taskWant ?? []) {
    if (!noField.some((e) => messageMatches(w, e.message))) problems.push(`$task: expected ${JSON.stringify(w)}, reported ${JSON.stringify(noField.map((e) => e.message))}`);
  }
  for (const e of errors) {
    if (e.dataType && e.path && errorPathListed(listed, e.dataType, e.path, !!e.rowless)) continue;
    if (!(e.dataType && e.path) && taskWant?.some((w) => messageMatches(w, e.message))) continue;
    problems.push(`unexpected error ${e.dataType && e.path ? `at ${e.dataType}: ${e.path}` : '(no field)'}: ${JSON.stringify(e.message)} (${e.source})`);
  }
  if (problems.length) fail(`validation differs:\n      ${[...new Set(problems)].join('\n      ')}`);
}

/** `stored` (subset) and `storedExact` (exhaustive) of a step's expectations, documents loaded; a data type in both fails. */
export function storedExpectations(ctx: RunContext, stored?: Record<string, Json>, storedExact?: Record<string, Json>) {
  const docs = new Map<string, Json>();
  const exact = new Set<string>();
  for (const [dt, d] of Object.entries(stored ?? {})) docs.set(dt, loadDocument(ctx, d));
  for (const [dt, d] of Object.entries(storedExact ?? {})) {
    if (docs.has(dt)) fail(`${dt} is under both stored and storedExact; give it under one of them`);
    docs.set(dt, loadDocument(ctx, d));
    exact.add(dt);
  }
  return { docs, exact };
}
