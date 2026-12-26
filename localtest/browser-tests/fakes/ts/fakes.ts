// Fakes of third-party services for browser tests: the client of the fakes' HTTP API and the pure checks of
// `expect.requests`. Meant to be folded into the browser-test runner (a `fake` step handler and the `requests` check of
// `expect`); a C# runner implements the same against the same API and fixtures (../spec/fixtures/).
import { readFileSync } from 'node:fs';
import path from 'node:path';

export type Json = null | boolean | number | string | Json[] | { [k: string]: Json };

/** A route as a test declares it (fakes.schema.json#/$defs/route). */
export interface Route {
  comment?: string;
  method?: string;
  path?: string;
  query?: Record<string, string>;
  headers?: Record<string, string>;
  body?: Json;
  bodyContains?: string;
  times?: number;
  respond?: {
    status?: number;
    headers?: Record<string, string>;
    json?: Json;
    text?: string;
    file?: string;
    base64?: string;
    contentType?: string;
    delayMs?: number;
  };
}

/** A `fake` step. */
export interface FakeStep {
  type: 'fake';
  comment?: string;
  service: string;
  routes: Route[];
}

/** One entry of `expect.requests`. */
export interface RequestExpectation {
  comment?: string;
  service: string;
  method?: string;
  path?: string;
  query?: Record<string, string>;
  headers?: Record<string, string>;
  body?: Json;
  bodyContains?: string;
  tokenClaims?: Record<string, Json>;
  count?: number;
}

/** A request as the fakes' API records it. */
export interface RecordedRequest {
  at: string;
  service: string;
  method: string;
  path: string;
  query: Record<string, string>;
  headers: Record<string, string>;
  body?: Json;
  bodyText?: string;
  bodyBase64?: string;
  tokenClaims?: Json;
  matched: boolean;
  route: number | null;
  status: number;
}

const CONTENT_TYPES: Record<string, string> = {
  '.json': 'application/json',
  '.xml': 'application/xml',
  '.txt': 'text/plain; charset=utf-8',
  '.pdf': 'application/pdf',
  '.html': 'text/html; charset=utf-8',
};

/** The routes as the API takes them: a `respond.file` (relative to the test file) becomes `base64`. */
export function routesForWire(routes: Route[], testDir: string): Route[] {
  return routes.map((r) => {
    if (!r.respond?.file) return r;
    const { file, ...respond } = r.respond;
    const full = path.resolve(testDir, file);
    return {
      ...r,
      respond: {
        ...respond,
        base64: readFileSync(full).toString('base64'),
        contentType: respond.contentType ?? CONTENT_TYPES[path.extname(full).toLowerCase()] ?? 'application/octet-stream',
      },
    };
  });
}

/** The client of `localtest/api/fakes/{org}/{app}` on `base` (the origin, or the standalone host's address). */
export class FakesClient {
  private readonly base: string;
  private readonly app: string;
  constructor(base: string, app: string) {
    this.base = base.replace(/\/$/, '');
    this.app = app;
  }

  /** Where the app's base URL for `service` must point. */
  serviceUrl(service: string): string {
    return `${this.base}/localtest/fakes/${this.app}/${service}/`;
  }

  async reset(): Promise<void> {
    await this.call('DELETE', '', undefined, 204);
  }

  async setRoutes(service: string, routes: Route[]): Promise<void> {
    await this.call('PUT', `/services/${encodeURIComponent(service)}`, { routes }, 204);
  }

  async requests(): Promise<RecordedRequest[]> {
    const res = await this.call('GET', '/requests', undefined, 200);
    return (await res.json()) as RecordedRequest[];
  }

  private async call(method: string, rel: string, body: unknown, expected: number): Promise<Response> {
    const url = `${this.base}/localtest/api/fakes/${this.app}${rel}`;
    const res = await fetch(url, {
      method,
      headers: body === undefined ? undefined : { 'content-type': 'application/json' },
      body: body === undefined ? undefined : JSON.stringify(body),
    });
    if (res.status !== expected) {
      throw new Error(`${method} ${url}: ${res.status} ${await res.text()}`);
    }
    return res;
  }
}

/** The subset comparison of the fakes (JsonSubset in C#): objects by their listed properties, arrays item by item. */
export function jsonContains(actual: Json | undefined, expected: Json): boolean {
  if (expected === null) return actual === null;
  if (Array.isArray(expected)) {
    return Array.isArray(actual) && actual.length === expected.length && expected.every((e, i) => jsonContains(actual[i], e));
  }
  if (typeof expected === 'object') {
    if (actual === null || typeof actual !== 'object' || Array.isArray(actual)) return false;
    return Object.entries(expected).every(([k, v]) => k in actual && jsonContains(actual[k], v));
  }
  return actual === expected;
}

/** Same path rule as the fake's routes: `*` one segment (or part of one), `**` last for any rest; segments decoded. */
export function pathMatches(pattern: string, actual: string): boolean {
  const p = pattern.replace(/^\//, '').split('/');
  const s = actual.replace(/^\//, '').split('/').map((x) => {
    try {
      return decodeURIComponent(x);
    } catch {
      return x;
    }
  });
  for (let i = 0; i < p.length; i++) {
    if (p[i] === '**' && i === p.length - 1) return true;
    if (i >= s.length) return false;
    const re = new RegExp('^' + p[i].split('*').map((x) => x.replace(/[.+?^${}()|[\]\\]/g, '\\$&')).join('.*') + '$');
    if (!re.test(s[i])) return false;
  }
  return p.length === s.length;
}

export function requestMatches(e: RequestExpectation, r: RecordedRequest): boolean {
  if (e.service !== r.service) return false;
  if (e.method && e.method.toUpperCase() !== r.method) return false;
  if (e.path && !pathMatches(e.path, r.path)) return false;
  for (const [k, v] of Object.entries(e.query ?? {})) if (r.query[k] !== v) return false;
  for (const [k, v] of Object.entries(e.headers ?? {})) if (r.headers[k.toLowerCase()] !== v) return false;
  if (e.bodyContains !== undefined && !(r.bodyText ?? JSON.stringify(r.body ?? '')).includes(e.bodyContains)) return false;
  if (e.body !== undefined && !jsonContains(r.body, e.body)) return false;
  if (e.tokenClaims !== undefined && !jsonContains(r.tokenClaims, e.tokenClaims as Json)) return false;
  return true;
}

function describe(e: RequestExpectation): string {
  return `${e.method ?? 'any'} ${e.service}${e.path ?? '/**'}`;
}

/**
 * The failures of `expected` against `recorded`: an expectation without `count` needs at least one matching request,
 * one with `count` exactly that many (0: none). Each failure names the requests the service did get, so the message
 * shows what the app sent instead.
 */
export function checkRequests(expected: RequestExpectation[], recorded: RecordedRequest[]): string[] {
  const failures: string[] = [];
  for (const e of expected) {
    const n = recorded.filter((r) => requestMatches(e, r)).length;
    const ok = e.count === undefined ? n >= 1 : n === e.count;
    if (!ok) {
      const seen = recorded.filter((r) => r.service === e.service).map((r) => `${r.method} ${r.path}`);
      failures.push(
        `${describe(e)}: expected ${e.count === undefined ? 'at least 1' : e.count} matching request(s), got ${n}` +
          (seen.length ? `; the service got: ${seen.join(', ')}` : '; the service got no requests'),
      );
    }
  }
  return failures;
}

/** Requests no route answered (the fake said 501): a test fails on them, naming what the app called undeclared. */
export function unmatchedRequests(recorded: RecordedRequest[]): string[] {
  return recorded.filter((r) => !r.matched).map((r) => `${r.method} ${r.service}${r.path} matched no fake route`);
}

/**
 * Waits until `expected` holds or `timeoutMs` passes: requests made at a task's end arrive after the process moved.
 * An expectation of `count: 0` is checked once, at the end of the wait for the others.
 */
export async function waitForRequests(
  client: FakesClient,
  expected: RequestExpectation[],
  timeoutMs: number,
): Promise<{ failures: string[]; recorded: RecordedRequest[] }> {
  const deadline = Date.now() + timeoutMs;
  const positive = expected.filter((e) => e.count !== 0);
  for (;;) {
    const recorded = await client.requests();
    const failures = checkRequests(positive, recorded);
    if (failures.length === 0 || Date.now() > deadline) {
      return { failures: checkRequests(expected, recorded), recorded };
    }
    await new Promise((r) => setTimeout(r, 250));
  }
}

/** localtest.fakes.json: where the app's third-party services are configured, and redirects for hard-coded ones. */
export interface AppDeclaration {
  settings?: Record<string, string>;
  redirects?: Record<string, string>;
}

/**
 * The app's environment for its fakes: each setting as `Section__Key` (an environment variable overrides
 * appsettings*.json in app-lib 8 and 9 alike) with `{{fake:<service>}}` (the service's root on the fakes, ending in
 * '/') and `{{origin}}` resolved; with `redirects`, the startup hook (`hookPath`) and its map.
 */
export function resolveEnvironment(
  declaration: AppDeclaration,
  fakesBase: string,
  origin: string,
  app: string,
  hookPath?: string,
): Record<string, string> {
  const client = new FakesClient(fakesBase, app);
  const resolve = (key: string, value: string) =>
    value.replace(/\{\{([^}]*)\}\}/g, (_, name: string) => {
      if (name === 'origin') return origin.replace(/\/$/, '');
      if (name.startsWith('fake:')) return client.serviceUrl(name.slice(5));
      throw new Error(`${key}: unknown placeholder {{${name}}}`);
    });
  const out: Record<string, string> = {};
  for (const [key, value] of Object.entries(declaration.settings ?? {})) out[key.replaceAll(':', '__')] = resolve(key, value);
  const redirects = Object.entries(declaration.redirects ?? {});
  if (redirects.length) {
    if (!hookPath) throw new Error('redirects need the startup hook (Localtest.Fakes.Redirect.dll)');
    out.DOTNET_STARTUP_HOOKS = hookPath;
    out.LOCALTEST_FAKES_REDIRECTS = JSON.stringify(Object.fromEntries(redirects.map(([k, v]) => [k, resolve(k, v)])));
  }
  return out;
}
