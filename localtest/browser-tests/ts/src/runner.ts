// Runs test files: validates them against the (per-app) schema, then runs each test's steps in a fresh browser context.
import { existsSync, mkdirSync, readdirSync, readFileSync, statSync, writeFileSync } from 'node:fs';
import { setTimeout as sleep } from 'node:timers/promises';
import path from 'node:path';
import { chromium, type Browser } from 'playwright-core';
import { AppModel, appIdOf, DirectorySource, HttpSource } from './app.ts';
import { APP_SCHEMA_FILE, generateAppSchema } from './appschema.ts';
import { StepFailure, type RunContext } from './context.ts';
import { DRIVERS, driverKey } from './drivers/detect.ts';
import { AppLauncher } from './applaunch.ts';
import { describeRequest, FakeSet, type FakeDeclaration, type FakeResponseSpec } from './fakes.ts';
import { FakeServer } from './fakeserver.ts';
import { handlerFor, type Step } from './registry.ts';
import { compile, loadBaseSchema, type Validate } from './schema.ts';
import './steps/session.ts';
import './steps/data.ts';
import './steps/other.ts';
import './steps/fake.ts';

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
  /**
   * Test the app as it runs (started by someone else) instead of starting it. Its environment cannot be set, so a
   * test that declares fakes fails.
   */
  appRunning?: boolean;
  /** How the runner starts the app with studioctl: process (default) or container. */
  appMode?: 'process' | 'container';
  /** studioctl run --runtime-version, for an app whose files don't show its library version. */
  runtimeVersion?: string;
  /** Container mode: a prebuilt image of the app (studioctl run --image-tag, --skip-build). */
  appImage?: string;
  /** Extra environment for the app on every start. */
  appEnv?: Record<string, string>;
  /** studioctl run --startup-timeout, in seconds. */
  appStartupTimeoutS?: number;
  /** The studioctl binary (default STUDIOCTL, else studioctl on PATH). */
  studioctl?: string;
  /** The interface the fakes listen on (default 127.0.0.1, 0.0.0.0 for an app in a container). */
  fakesListen?: string;
  /**
   * The port of each fake (default a free port). With appRunning these are the fakes the caller started the app with
   * (each fake's variable at that port): only they are served, and a test declaring another one fails.
   */
  fakePorts?: Record<string, number>;
  /**
   * For a caller that starts the app itself once the fakes listen (studioctl app test): the runner writes
   * `fakes-listening.json` (each fake's port) here, then waits for a file `app-started` before the first test.
   */
  controlDir?: string;
  /** Write the generated per-app schema to this file instead of beside the tests (the caller copies it there). */
  schemaOut?: string;
  /** write: regenerate the per-app schema and write it when it changed; check: fail when the file differs. */
  schemaMode: 'write' | 'check';
  log: (line: string) => void;
}

interface TestFile {
  file: string;
  doc: { name: string; app: string; fakes?: Record<string, FakeDeclaration>; steps: Step[] };
  raw: unknown;
}

/** Everything about a test's fakes that can be checked before the app starts: names, route keys, files. */
export function checkFakes(doc: TestFile['doc'], testDir: string): string[] {
  try {
    const set = new FakeSet(doc.fakes, testDir);
    for (const [i, step] of doc.steps.entries()) {
      if (step.type !== 'fake') continue;
      try {
        set.apply(step.name as string, step.routes as Record<string, FakeResponseSpec | null>, testDir);
      } catch (e) {
        return [`/steps/${i} ${(e as Error).message}`];
      }
    }
    const envs = Object.values(doc.fakes ?? {}).map((d) => d.env);
    const twice = envs.find((e, i) => envs.indexOf(e) !== i);
    if (twice) return [`/fakes two fakes set ${twice}`];
  } catch (e) {
    return [`/fakes ${(e as Error).message}`];
  }
  return [];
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

/** Folders beside tests that hold no tests: uploads, expected documents, and results. */
const SKIPPED_DIRS = new Set(['files', 'expected', 'node_modules', 'test-results']);

export function findTestFiles(p: string): string[] {
  if (statSync(p).isFile()) return [path.resolve(p)];
  const out: string[] = [];
  for (const e of readdirSync(p, { withFileTypes: true }).sort((a, b) => a.name.localeCompare(b.name))) {
    const full = path.join(p, e.name);
    if (e.isDirectory()) {
      if (SKIPPED_DIRS.has(e.name) || e.name.startsWith('.')) continue;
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
  if (opts.schemaOut && opts.schemaMode === 'write') {
    writeFileSync(opts.schemaOut, gen.text);
    return { validate: compile(gen.schema), problems };
  }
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
      const schemaErrors = validate(t.raw);
      const errors = [...problems, ...schemaErrors, ...(schemaErrors.length ? [] : checkFakes(t.doc, path.dirname(t.file)))];
      if (errors.length) {
        results.push({ file: t.file, name: t.doc?.name ?? path.basename(t.file), ok: false, steps: [], error: `invalid test file:\n    ${errors.join('\n    ')}` });
        opts.log(`FAIL ${path.relative(process.cwd(), t.file)}: invalid test file\n    ${errors.join('\n    ')}`);
      } else runnable.push(t);
    }
  }
  if (runnable.length === 0) return results;

  const mode = opts.appMode ?? 'process';
  let launcher: AppLauncher | undefined;
  if (!opts.appRunning) {
    if (!opts.appDir) throw new Error('the runner starts the app and needs its checkout: pass --app-dir, or --app-running to test an app that runs already');
    launcher = new AppLauncher({
      appDir: path.resolve(opts.appDir), mode, runtimeVersion: opts.runtimeVersion, image: opts.appImage, extraEnv: opts.appEnv ?? {},
      startupTimeoutS: opts.appStartupTimeoutS, studioctl: opts.studioctl ?? process.env.STUDIOCTL ?? 'studioctl', log: opts.log,
    }, async (appId) => (await fetch(`${opts.origin}/${appId}/api/v1/applicationmetadata`).catch(() => undefined))?.status === 200);
  }
  // The runner that starts the app serves every fake its tests declare; for an app someone else started (appRunning),
  // the fakes that caller pointed the app at (fakePorts).
  const names = launcher ? new Set(runnable.flatMap((t) => Object.keys(t.doc.fakes ?? {}))) : new Set(Object.keys(opts.fakePorts ?? {}));
  let server: FakeServer | undefined;
  let addresses: Record<string, string> = {};
  let ports: Record<string, number> = {};
  if (names.size) {
    const host = opts.fakesListen ?? (mode === 'container' ? '0.0.0.0' : '127.0.0.1');
    server = new FakeServer({ host, ports: opts.fakePorts });
    ports = await server.start(names);
    // The app reaches the platform at the public origin's host, on the host and in a container alike (in a container
    // that name is mapped to the host gateway), so each fake is on that host at its own port.
    const appHost = new URL(opts.origin).hostname;
    addresses = Object.fromEntries(Object.entries(ports).map(([n, p]) => [n, `http://${appHost}:${p}`]));
    const listening = Object.entries(ports).map(([n, p]) => `${n} on ${host}:${p}`).join(', ');
    opts.log(`fakes: ${listening}${launcher ? `; the app is given http://${appHost}:<port>/` : ''}`);
  }
  const served = new Set(Object.keys(ports));
  const stopAll = async () => {
    await launcher?.stop();
    await server?.stop();
  };
  const onSignal = () => {
    stopAll().finally(() => process.exit(130));
  };
  process.once('SIGINT', onSignal);
  process.once('SIGTERM', onSignal);

  if (opts.controlDir) {
    try {
      await handOver(opts.controlDir, ports, opts.log);
    } catch (e) {
      await stopAll();
      throw e;
    }
  }
  const browser = await chromium.launch({
    executablePath: opts.browserPath || process.env.CHROME_PATH || undefined,
    headless: !opts.headed,
  });
  try {
    for (const t of runnable) {
      const fakes = new FakeSet(t.doc.fakes, path.dirname(t.file));
      const pre = await prepareApp(t, opts, launcher, served, () => fakes.appEnv(addresses));
      if (pre) {
        opts.log(`\nTEST ${path.relative(process.cwd(), t.file)}: ${t.doc.name}\n  FAIL ${pre}`);
        results.push({ file: t.file, name: t.doc.name, ok: false, steps: [], error: pre });
        continue;
      }
      if (server) server.current = fakes;
      try {
        results.push(await runOne(browser, t, opts, fakes));
      } finally {
        if (server) server.current = undefined;
      }
    }
  } finally {
    await browser.close();
    process.removeListener('SIGINT', onSignal);
    process.removeListener('SIGTERM', onSignal);
    await stopAll();
    if (server?.stray.length) opts.log(`note: the fakes got ${server.stray.length} request(s) between tests: ${server.stray.slice(0, 5).join(', ')}`);
  }
  return results;
}

/** How long a caller that starts the app (controlDir) may take before the runner gives up. */
const HAND_OVER_TIMEOUT_MS = 15 * 60 * 1000;

/** Tells the caller where the fakes listen, then waits until it says the app runs (controlDir). */
export async function handOver(dir: string, ports: Record<string, number>, log: (line: string) => void): Promise<void> {
  mkdirSync(dir, { recursive: true });
  writeFileSync(path.join(dir, 'fakes-listening.json'), `${JSON.stringify(ports)}\n`);
  log('waiting for the app to start');
  const started = Date.now();
  while (!existsSync(path.join(dir, 'app-started'))) {
    if (Date.now() - started > HAND_OVER_TIMEOUT_MS) throw new Error(`the app was not started within ${HAND_OVER_TIMEOUT_MS / 60000} minutes (no ${path.join(dir, 'app-started')})`);
    await sleep(200);
  }
}

/** Starts (or restarts) the app for a test; returns why the test cannot run, or undefined. */
async function prepareApp(
  t: TestFile, opts: RunOptions, launcher: AppLauncher | undefined, served: Set<string>, env: () => Record<string, string>,
): Promise<string | undefined> {
  if (!launcher) {
    const missing = Object.keys(t.doc.fakes ?? {}).filter((n) => !served.has(n));
    return missing.length
      ? `the test declares fakes (${missing.join(', ')}) the app was not started with: with --app-running the runner does not ` +
          `start the app. Run without --app-running and with --app-dir, or start the app with each fake's variable at a port ` +
          `and pass --fake-port NAME=PORT (studioctl app test does both)`
      : undefined;
  }
  const dirApp = appIdOf(opts.appDir!);
  if (dirApp !== t.doc.app) return `cannot start ${t.doc.app}: --app-dir is ${dirApp}`;
  try {
    await launcher.ensure(t.doc.app, env());
  } catch (e) {
    return (e as Error).message;
  }
  return undefined;
}

async function runOne(browser: Browser, t: TestFile, opts: RunOptions, fakes: FakeSet): Promise<TestResult> {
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
      driverOptions, fakes, supplied: new Map(), uploaded: new Map(), uploadedTags: new Map(), unfilled: new Map(), timeoutMs: opts.timeoutMs, notes: [], artifactsDir: path.join(opts.artifactsDir, slug(`${path.basename(t.file, '.json')}`)),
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
  // Always on: a request to a fake that no route answered fails the test, also when a step failed first.
  const undeclared = fakes.undeclared();
  if (undeclared.length) {
    const counts = new Map<string, number>();
    for (const r of undeclared) counts.set(describeRequest(r), (counts.get(describeRequest(r)) ?? 0) + 1);
    const lines = [...counts].map(([l, n]) => (n > 1 ? `${l} (${n} times)` : l));
    const msg = `the app made ${undeclared.length} request(s) the test's fakes do not declare:\n      ${lines.join('\n      ')}`;
    result.ok = false;
    result.error = result.error ? `${result.error}\n${msg}` : msg;
    opts.log(`  FAIL fakes       ${msg}`);
  } else if (fakes.requests.length) {
    opts.log(`  ok   fakes       ${fakes.requests.length} request(s), all declared`);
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
