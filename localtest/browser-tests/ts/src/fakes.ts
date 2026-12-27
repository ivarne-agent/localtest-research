// Fakes of the external HTTP services an app calls: the routes a test declares, how a request picks one, and what
// the fake records. Pure: the HTTP server around it is fakeserver.ts. The rules are spec/semantics.md, "Fakes";
// spec/fixtures/fakes.json pins them for every runner.
import { existsSync, readFileSync } from 'node:fs';
import path from 'node:path';

/** A response as the test file writes it. `null` in a `fake` step removes the route. */
export interface FakeResponseSpec {
  status?: number;
  headers?: Record<string, string>;
  contentType?: string;
  json?: unknown;
  file?: string;
}

export interface FakeDeclaration {
  env: string;
  routes?: Record<string, FakeResponseSpec>;
}

/** A response ready to send: the file read, the content type decided. */
export interface FakeResponse {
  status: number;
  headers: Record<string, string>;
  body: Buffer;
}

export interface Route {
  key: string;
  method: string;
  pattern: string;
  /** Characters of the pattern that are not wildcards: more is more specific. */
  literal: number;
  exact: boolean;
  /** Install order: of two equally specific routes the later one wins. */
  seq: number;
  response: FakeResponse;
}

export interface RecordedRequest {
  fake: string;
  method: string;
  /** The request's path with the query, as sent (the fake's address has no path of its own). */
  path: string;
  headers: Record<string, string>;
  body: string;
  /** The route that answered, or null when none did (an undeclared request). */
  route: string | null;
  status: number;
}

export const METHODS = ['GET', 'POST', 'PUT', 'PATCH', 'DELETE', 'HEAD', 'OPTIONS'] as const;
const KEY = new RegExp(`^(${METHODS.join('|')}) (/\\S*)$`);
export const FAKE_NAME = /^[a-z0-9][a-z0-9-]*$/;
/** The status of an undeclared request: not a status an app treats as a domain answer (404 "not found"). */
export const UNDECLARED_STATUS = 501;
/** A recorded body is cut here. */
const MAX_BODY = 1 << 20;

const CONTENT_TYPES: Record<string, string> = {
  '.json': 'application/json',
  '.xml': 'application/xml',
  '.txt': 'text/plain; charset=utf-8',
  '.html': 'text/html; charset=utf-8',
  '.csv': 'text/csv; charset=utf-8',
  '.pdf': 'application/pdf',
  '.png': 'image/png',
  '.jpg': 'image/jpeg',
  '.jpeg': 'image/jpeg',
  '.gif': 'image/gif',
  '.svg': 'image/svg+xml',
};

export function contentTypeFor(file: string): string {
  return CONTENT_TYPES[path.extname(file).toLowerCase()] ?? 'application/octet-stream';
}

/** `GET /api/v1/person/*` → method and pattern; throws on a key that is not METHOD and a path starting with `/`. */
export function parseRouteKey(key: string): { method: string; pattern: string } {
  const m = KEY.exec(key);
  if (!m) throw new Error(`route "${key}" must be a method (${METHODS.join(', ')}), one space and a path starting with /`);
  return { method: m[1], pattern: m[2] };
}

function patternRegex(pattern: string): RegExp {
  let re = '';
  for (let i = 0; i < pattern.length; i++) {
    const c = pattern[i];
    if (c === '*' && pattern[i + 1] === '*') {
      re += '.*';
      i++;
    } else if (c === '*') re += '[^/]*';
    else re += c.replace(/[.+?^${}()|[\]\\]/g, '\\$&');
  }
  return new RegExp(`^${re}$`);
}

/** The path a pattern is matched against: the request's path without the query, percent-decoded per segment. */
export function matchPath(rawPath: string): string {
  const noQuery = rawPath.split('?')[0] || '/';
  return noQuery.split('/').map((seg) => {
    try {
      return decodeURIComponent(seg);
    } catch {
      return seg;
    }
  }).join('/');
}

/** Reads a response spec into a response: `file` relative to baseDir, the content type from its extension. */
export function buildResponse(spec: FakeResponseSpec, baseDir: string): FakeResponse {
  if (spec.json !== undefined && spec.file !== undefined) throw new Error('a response has json or file, not both');
  const headers: Record<string, string> = {};
  let body = Buffer.alloc(0);
  let type: string | undefined;
  if (spec.file !== undefined) {
    const f = path.resolve(baseDir, spec.file);
    if (!existsSync(f)) throw new Error(`response file ${spec.file} not found (relative to ${baseDir})`);
    body = readFileSync(f);
    type = contentTypeFor(f);
  } else if (spec.json !== undefined) {
    body = Buffer.from(JSON.stringify(spec.json));
    type = 'application/json';
  }
  if (spec.contentType) type = spec.contentType;
  if (type) headers['content-type'] = type;
  for (const [k, v] of Object.entries(spec.headers ?? {})) headers[k.toLowerCase()] = v;
  return { status: spec.status ?? 200, headers, body };
}

/** The routes of one fake, and the choice of route for a request. */
export class FakeRoutes {
  private routes = new Map<string, Route & { regex: RegExp }>();
  private seq = 0;

  /** Adds or replaces routes by key; a null value removes the route. */
  apply(routes: Record<string, FakeResponseSpec | null>, baseDir: string): void {
    // Everything is checked before anything changes, so a bad step leaves the routes as they were.
    const next: [string, (Route & { regex: RegExp }) | null][] = [];
    for (const [key, spec] of Object.entries(routes)) {
      const { method, pattern } = parseRouteKey(key);
      if (spec === null) {
        next.push([key, null]);
        continue;
      }
      let response: FakeResponse;
      try {
        response = buildResponse(spec, baseDir);
      } catch (e) {
        throw new Error(`route "${key}": ${(e as Error).message}`);
      }
      const literal = pattern.replace(/\*/g, '').length;
      next.push([key, { key, method, pattern, literal, exact: !pattern.includes('*'), seq: 0, response, regex: patternRegex(pattern) }]);
    }
    for (const [key, r] of next) {
      if (r === null) this.routes.delete(key);
      else {
        r.seq = ++this.seq;
        this.routes.set(key, r);
      }
    }
  }

  /**
   * The route for a request, or undefined. Same method, pattern matching the decoded path; of several, an exact path
   * before any pattern, then the one with the most literal characters, then the one installed last.
   */
  match(method: string, rawPath: string): Route | undefined {
    const p = matchPath(rawPath);
    let best: (Route & { regex: RegExp }) | undefined;
    for (const r of this.routes.values()) {
      if (r.method !== method.toUpperCase() || !r.regex.test(p)) continue;
      if (!best || better(r, best)) best = r;
    }
    return best;
  }

  keys(): string[] {
    return [...this.routes.keys()];
  }
}

function better(a: Route, b: Route): boolean {
  if (a.exact !== b.exact) return a.exact;
  if (a.literal !== b.literal) return a.literal > b.literal;
  return a.seq > b.seq;
}

/** One test's fakes: the routes per declared fake and every request they got. Created fresh for each test. */
export class FakeSet {
  readonly fakes = new Map<string, { env: string; routes: FakeRoutes }>();
  readonly requests: RecordedRequest[] = [];

  /** The test file's top-level `fakes`, with files relative to the test file's folder. */
  constructor(declared: Record<string, FakeDeclaration> | undefined, testDir: string) {
    for (const [name, d] of Object.entries(declared ?? {})) {
      if (!FAKE_NAME.test(name)) throw new Error(`fake name "${name}" must be lower-case letters, digits and -`);
      const routes = new FakeRoutes();
      try {
        routes.apply(d.routes ?? {}, testDir);
      } catch (e) {
        throw new Error(`fake ${name}: ${(e as Error).message}`);
      }
      this.fakes.set(name, { env: d.env, routes });
    }
  }

  /** A `fake` step: adds or replaces (null: removes) routes of a declared fake from now on. */
  apply(name: string, routes: Record<string, FakeResponseSpec | null>, testDir: string): void {
    const f = this.fakes.get(name);
    if (!f) throw new Error(`fake ${name} is not declared in the test's top-level "fakes" (declared: ${[...this.fakes.keys()].join(', ') || 'none'})`);
    f.routes.apply(routes, testDir);
  }

  /**
   * Answers a request that reached the fake `name` (each fake has an address of its own: the listener says which) and
   * records it. `url` is the request's path with its query, as sent.
   */
  handle(name: string, method: string, url: string, headers: Record<string, string>, body: Buffer): FakeResponse {
    const rest = url.startsWith('/') ? url : `/${url}`;
    const fake = this.fakes.get(name);
    const route = fake?.routes.match(method, rest);
    const response = route?.response ?? undeclared(fake !== undefined, name, method, rest);
    this.requests.push({
      fake: name, method: method.toUpperCase(), path: rest, headers,
      body: body.subarray(0, MAX_BODY).toString('utf8'), route: route?.key ?? null, status: response.status,
    });
    return response;
  }

  undeclared(): RecordedRequest[] {
    return this.requests.filter((r) => r.route === null);
  }

  /** The environment the app needs: each fake's `env` → its address (`addresses`, by fake name), with a trailing slash. */
  appEnv(addresses: Record<string, string>): Record<string, string> {
    return appEnvFor(Object.fromEntries([...this.fakes].map(([n, f]) => [n, { env: f.env }])), addresses);
  }
}

/** `fakes` of a test file and each fake's address → the variables the app is started with. */
export function appEnvFor(declared: Record<string, { env: string }> | undefined, addresses: Record<string, string>): Record<string, string> {
  const out: Record<string, string> = {};
  for (const [name, d] of Object.entries(declared ?? {})) {
    const address = addresses[name];
    if (address === undefined) throw new Error(`fake ${name} has no address`);
    out[d.env] = `${address.replace(/\/+$/, '')}/`;
  }
  return out;
}

function undeclared(declared: boolean, name: string, method: string, rest: string): FakeResponse {
  const problem = declared
    ? { title: `Request not declared for fake '${name}'`, status: UNDECLARED_STATUS,
        detail: `${method.toUpperCase()} ${rest} is not declared in the test; declare it in the test's "fakes" or in a "fake" step. The test fails.` }
    : { title: `The test declares no fake '${name}'`, status: UNDECLARED_STATUS,
        detail: `${method.toUpperCase()} ${rest} reached the fake '${name}', which the running test does not declare. The test fails.` };
  return { status: UNDECLARED_STATUS, headers: { 'content-type': 'application/problem+json' }, body: Buffer.from(JSON.stringify(problem)) };
}

export function describeRequest(r: RecordedRequest): string {
  return `${r.method} ${r.fake}${r.path} -> ${r.status}`;
}
