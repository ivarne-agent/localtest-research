// The HTTP listeners the runner serves the fakes from, one per fake name and port, for the whole run; each test installs
// its own FakeSet. A fake has an address of its own (no path), so an app that requests root-relative paths reaches it.
// Where they listen and the addresses the app is given are the runner's options (spec/semantics.md, "Where the fakes
// are served").
import { createServer, type IncomingMessage, type Server, type ServerResponse } from 'node:http';
import type { AddressInfo } from 'node:net';
import { FakeSet, UNDECLARED_STATUS } from './fakes.ts';

export interface FakeServerOptions {
  /** The interface to listen on: 127.0.0.1 for an app on the host, 0.0.0.0 for one in a container. */
  host: string;
  /** The port per fake name; a name not listed (or 0) gets a free port. */
  ports?: Record<string, number>;
}

export class FakeServer {
  private servers: Server[] = [];
  current?: FakeSet;
  /** Requests that arrived while no test ran (an app still busy after its test, or another caller). */
  readonly stray: string[] = [];

  private readonly opts: FakeServerOptions;

  constructor(opts: FakeServerOptions) {
    this.opts = opts;
  }

  /** Listens for each fake name; returns the port of each. */
  async start(names: Iterable<string>): Promise<Record<string, number>> {
    const bound: Record<string, number> = {};
    for (const name of [...new Set(names)].sort()) {
      const server = createServer((req, res) => this.answer(name, req, res));
      this.servers.push(server);
      await new Promise<void>((resolve, reject) => {
        server.once('error', reject);
        server.listen(this.opts.ports?.[name] ?? 0, this.opts.host, () => resolve());
      });
      bound[name] = (server.address() as AddressInfo).port;
    }
    return bound;
  }

  private answer(name: string, req: IncomingMessage, res: ServerResponse): void {
    readBody(req).then((body) => {
      const headers: Record<string, string> = {};
      for (const [k, v] of Object.entries(req.headers)) if (v !== undefined) headers[k] = Array.isArray(v) ? v.join(', ') : v;
      const set = this.current;
      if (!set) {
        this.stray.push(`${req.method} ${name}${req.url}`);
        res.writeHead(UNDECLARED_STATUS, { 'content-type': 'application/problem+json' });
        res.end(JSON.stringify({ title: 'No test is running', status: UNDECLARED_STATUS, detail: `${req.method} ${req.url} reached the fake '${name}' between tests` }));
        return;
      }
      const r = set.handle(name, req.method ?? 'GET', req.url ?? '/', headers, body);
      res.writeHead(r.status, { ...r.headers, 'content-length': String(r.body.length) });
      res.end(req.method === 'HEAD' ? undefined : r.body);
    }, (e) => {
      res.writeHead(400);
      res.end(String(e));
    });
  }

  async stop(): Promise<void> {
    await Promise.all(this.servers.map((s) => {
      s.closeAllConnections();
      return new Promise<void>((resolve) => s.close(() => resolve()));
    }));
    this.servers = [];
  }
}

/** `--fake-port name=port` values → ports by name. */
export function parseFakePorts(list: string[] | undefined): Record<string, number> {
  const out: Record<string, number> = {};
  for (const e of list ?? []) {
    const m = /^([a-z0-9][a-z0-9-]*)=(\d+)$/.exec(e);
    if (!m || Number(m[2]) > 65535) throw new Error(`--fake-port must be NAME=PORT (a fake's name and a port), not ${e}`);
    out[m[1]] = Number(m[2]);
  }
  return out;
}

function readBody(req: IncomingMessage): Promise<Buffer> {
  return new Promise((resolve, reject) => {
    const chunks: Buffer[] = [];
    req.on('data', (c: Buffer) => chunks.push(c));
    req.on('end', () => resolve(Buffer.concat(chunks)));
    req.on('error', reject);
  });
}
