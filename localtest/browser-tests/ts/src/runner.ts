// Runs test files: validates them against the (per-app) schema, then runs each test's steps in a fresh browser context.
import { existsSync, mkdirSync, readdirSync, readFileSync, statSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { chromium, type Browser } from 'playwright-core';
import { AppModel, appIdOf, DirectorySource, HttpSource } from './app.ts';
import { APP_SCHEMA_FILE, generateAppSchema } from './appschema.ts';
import { StepFailure, type RunContext } from './context.ts';
import { DRIVERS, driverKey } from './drivers/detect.ts';
import { handlerFor, type Step } from './registry.ts';
import { compile, loadBaseSchema, type Validate } from './schema.ts';
import './steps/session.ts';
import './steps/data.ts';
import './steps/other.ts';

export interface RunOptions {
  paths: string[];
  origin: string;
  appDir?: string;
  frontendVersion?: string;
  driver?: string;
  timeoutMs: number;
  artifactsDir: string;
  browserPath?: string;
  headed: boolean;
  /** Accept any TLS certificate in the browser (behind a TLS-intercepting proxy whose CA the browser lacks). */
  ignoreHttpsErrors?: boolean;
  /** write: regenerate the per-app schema and write it when it changed; check: fail when the file differs. */
  schemaMode: 'write' | 'check';
  log: (line: string) => void;
}

interface TestFile {
  file: string;
  doc: { name: string; app: string; steps: Step[] };
  raw: unknown;
}

export interface StepResult {
  index: number;
  type: string;
  ok: boolean;
  ms: number;
  error?: string;
  notes: string[];
}

export interface TestResult {
  file: string;
  name: string;
  ok: boolean;
  steps: StepResult[];
  error?: string;
  artifacts?: string[];
}

export function findTestFiles(p: string): string[] {
  if (statSync(p).isFile()) return [path.resolve(p)];
  const out: string[] = [];
  for (const e of readdirSync(p, { withFileTypes: true }).sort((a, b) => a.name.localeCompare(b.name))) {
    const full = path.join(p, e.name);
    if (e.isDirectory()) {
      if (e.name === 'files' || e.name === 'expected' || e.name === 'node_modules' || e.name.startsWith('.')) continue;
      out.push(...findTestFiles(full));
    } else if (e.name.endsWith('.json') && !e.name.endsWith('.schema.json')) out.push(path.resolve(full));
  }
  return out;
}

function slug(s: string): string {
  return s.toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '').slice(0, 60);
}

function secs(ms: number): string {
  return `${(ms / 1000).toFixed(1)} s`;
}

/** Regenerate the per-app schema beside the tests; returns the validator to use for that app's tests. */
function appSchema(opts: RunOptions, appId: string, dirs: Set<string>, base: Record<string, unknown>): { validate: Validate; problems: string[] } {
  const problems: string[] = [];
  if (!opts.appDir) {
    // Without the app checkout, a committed per-app schema beside the tests is still the best check available.
    const existing = [...dirs].map((d) => path.join(d, APP_SCHEMA_FILE)).find((f) => existsSync(f));
    if (existing) return { validate: compile(JSON.parse(readFileSync(existing, 'utf8'))), problems };
    return { validate: compile(base), problems };
  }
  if (appIdOf(opts.appDir) !== appId) return { validate: compile(base), problems };
  const gen = generateAppSchema(base, opts.appDir);
  for (const n of gen.notes) opts.log(`note: ${n}`);
  for (const d of dirs) {
    const f = path.join(d, APP_SCHEMA_FILE);
    const current = existsSync(f) ? readFileSync(f, 'utf8') : undefined;
    if (current === gen.text) continue;
    if (opts.schemaMode === 'check') {
      problems.push(`${f} is ${current === undefined ? 'missing' : 'out of date'}; run without --check-schema (or the schema command) and commit it`);
      continue;
    }
    try {
      writeFileSync(f, gen.text);
      opts.log(`schema: wrote ${f}`);
    } catch (e) {
      opts.log(`warning: could not write ${f} (${(e as Error).message}); validating against the generated schema in memory`);
    }
  }
  return { validate: compile(gen.schema), problems };
}

export async function runTests(opts: RunOptions): Promise<TestResult[]> {
  const files = opts.paths.flatMap(findTestFiles);
  if (files.length === 0) throw new Error(`no test files in ${opts.paths.join(', ')}`);
  const base = loadBaseSchema();
  const results: TestResult[] = [];
  const tests: TestFile[] = [];
  for (const file of files) {
    try {
      const raw = JSON.parse(readFileSync(file, 'utf8'));
      tests.push({ file, raw, doc: raw });
    } catch (e) {
      results.push({ file, name: path.basename(file), ok: false, steps: [], error: `not JSON: ${(e as Error).message}` });
    }
  }
  const byApp = new Map<string, TestFile[]>();
  for (const t of tests) {
    const app = typeof t.doc?.app === 'string' ? t.doc.app : '';
    byApp.set(app, [...(byApp.get(app) ?? []), t]);
  }
  const runnable: TestFile[] = [];
  for (const [app, list] of byApp) {
    const { validate, problems } = appSchema(opts, app, new Set(list.map((t) => path.dirname(t.file))), base);
    for (const t of list) {
      const errors = [...problems, ...validate(t.raw)];
      if (errors.length) {
        results.push({ file: t.file, name: t.doc?.name ?? path.basename(t.file), ok: false, steps: [], error: `invalid test file:\n    ${errors.join('\n    ')}` });
        opts.log(`FAIL ${path.relative(process.cwd(), t.file)}: invalid test file\n    ${errors.join('\n    ')}`);
      } else runnable.push(t);
    }
  }
  if (runnable.length === 0) return results;

  const browser = await chromium.launch({
    executablePath: opts.browserPath || process.env.CHROME_PATH || undefined,
    headless: !opts.headed,
  });
  try {
    for (const t of runnable) results.push(await runOne(browser, t, opts));
  } finally {
    await browser.close();
  }
  return results;
}

async function runOne(browser: Browser, t: TestFile, opts: RunOptions): Promise<TestResult> {
  const rel = path.relative(process.cwd(), t.file);
  opts.log(`\nTEST ${rel}: ${t.doc.name}`);
  const appBase = `${opts.origin}/${t.doc.app}`;
  const context = await browser.newContext({ viewport: { width: 1280, height: 1000 }, ignoreHTTPSErrors: !!opts.ignoreHttpsErrors });
  await context.tracing.start({ screenshots: true, snapshots: true, sources: false });
  const page = await context.newPage();
  page.setDefaultTimeout(opts.timeoutMs);
  const fetchJson = async (url: string) => {
    const r = await fetch(url, { headers: { Accept: 'application/json' } });
    const text = await r.text();
    let body: unknown = text;
    try {
      body = JSON.parse(text);
    } catch { /* not JSON */ }
    return { status: r.status, body };
  };
  const result: TestResult = { file: t.file, name: t.doc.name, ok: true, steps: [] };
  try {
    const http = new HttpSource(appBase, fetchJson);
    const meta = await http.metadata();
    const dk = driverKey(meta, opts.driver);
    const useDir = opts.appDir && meta.id === appIdOf(opts.appDir);
    const model = new AppModel(useDir ? new DirectorySource(opts.appDir!) : http);
    const driverOptions = { appBase, frontendVersion: opts.frontendVersion, timeoutMs: opts.timeoutMs };
    const driver = DRIVERS[dk.key](page, driverOptions);
    opts.log(`     app-lib ${meta.altinnNugetVersion ?? '?'} → driver ${driver.name}${dk.note ? ` (${dk.note})` : ''}; layouts from ${model.source.describe()}`);
    const ctx: RunContext = {
      origin: opts.origin, appId: t.doc.app, appBase, testDir: path.dirname(t.file), model, browser, context, page, driver,
      driverOptions, supplied: new Map(), uploaded: new Map(), uploadedTags: new Map(), unfilled: new Map(), timeoutMs: opts.timeoutMs, notes: [], artifactsDir: path.join(opts.artifactsDir, slug(`${path.basename(t.file, '.json')}`)),
    };
    for (const [i, step] of t.doc.steps.entries()) {
      const h = handlerFor(step.type);
      ctx.notes = [];
      const started = Date.now();
      const label = `${String(i + 1).padStart(2)} ${step.type.padEnd(11)} ${h.describe(step as never)}`;
      try {
        await h.run(step as never, ctx);
        const ms = Date.now() - started;
        result.steps.push({ index: i + 1, type: step.type, ok: true, ms, notes: ctx.notes });
        opts.log(`  ok   ${label} (${secs(ms)})${ctx.notes.length ? `\n         ${ctx.notes.join('\n         ')}` : ''}`);
      } catch (e) {
        const ms = Date.now() - started;
        const msg = e instanceof StepFailure ? e.message : `${(e as Error).message?.split('\n').slice(0, 6).join('\n      ')}`;
        result.ok = false;
        result.steps.push({ index: i + 1, type: step.type, ok: false, ms, error: msg, notes: ctx.notes });
        opts.log(`  FAIL ${label} (${secs(ms)})${ctx.notes.length ? `\n         ${ctx.notes.join('\n         ')}` : ''}\n      ${msg}`);
        for (const rest of t.doc.steps.slice(i + 1)) opts.log(`  skip ${String(t.doc.steps.indexOf(rest) + 1).padStart(2)} ${rest.type}`);
        break;
      }
    }
  } catch (e) {
    result.ok = false;
    result.error = (e as Error).message;
    opts.log(`  FAIL ${(e as Error).message}`);
  }
  if (!result.ok) {
    const dir = path.join(opts.artifactsDir, slug(`${path.basename(t.file, '.json')}`));
    mkdirSync(dir, { recursive: true });
    const shot = path.join(dir, 'failure.png');
    const trace = path.join(dir, 'trace.zip');
    await page.screenshot({ path: shot, fullPage: true }).catch(() => undefined);
    await context.tracing.stop({ path: trace }).catch(() => undefined);
    result.artifacts = [shot, trace];
    opts.log(`     artifacts: ${shot}\n                ${trace} (npx playwright show-trace)`);
  } else {
    await context.tracing.stop();
  }
  await context.close();
  return result;
}
