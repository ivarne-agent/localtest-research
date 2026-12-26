// The HTTP server the runner serves the fakes from, for the whole run; each test installs its own FakeSet.
// Where it listens and the address the app is given are the runner's options (spec/semantics.md, "Where the fakes
// are served").
import { createServer, type IncomingMessage, type Server } from 'node:http';
import type { AddressInfo } from 'node:net';
import { FakeSet, UNDECLARED_STATUS } from './fakes.ts';

export interface FakeServerOptions {
  /** host:port to listen on; port 0 picks a free one. */
  listen: string;
  log?: (line: string) => void;
}

export class FakeServer {
  private server?: Server;
  current?: FakeSet;
  /** Requests that arrived while no test ran (an app still busy after its test, or another caller). */
  readonly stray: string[] = [];

  private readonly opts: FakeServerOptions;

  constructor(opts: FakeServerOptions) {
    this.opts = opts;
  }

  async start(): Promise<{ host: string; port: number }> {
    const { host, port } = parseListen(this.opts.listen);
    this.server = createServer((req, res) => {
      readBody(req).then((body) => {
        const headers: Record<string, string> = {};
        for (const [k, v] of Object.entries(req.headers)) if (v !== undefined) headers[k] = Array.isArray(v) ? v.join(', ') : v;
        const set = this.current;
        if (!set) {
          this.stray.push(`${req.method} ${req.url}`);
          res.writeHead(UNDECLARED_STATUS, { 'content-type': 'application/problem+json' });
          res.end(JSON.stringify({ title: 'No test is running', status: UNDECLARED_STATUS, detail: `${req.method} ${req.url} arrived between tests` }));
          return;
        }
        const r = set.handle(req.method ?? 'GET', req.url ?? '/', headers, body);
        res.writeHead(r.status, { ...r.headers, 'content-length': String(r.body.length) });
        res.end(req.method === 'HEAD' ? undefined : r.body);
      }, (e) => {
        res.writeHead(400);
        res.end(String(e));
      });
    });
    await new Promise<void>((resolve, reject) => {
      this.server!.once('error', reject);
      this.server!.listen(port, host, () => resolve());
    });
    const addr = this.server.address() as AddressInfo;
    return { host, port: addr.port };
  }

  async stop(): Promise<void> {
    if (!this.server) return;
    this.server.closeAllConnections();
    await new Promise<void>((resolve) => this.server!.close(() => resolve()));
    this.server = undefined;
  }
}

export function parseListen(listen: string): { host: string; port: number } {
  const m = /^(.*):(\d+)$/.exec(listen);
  if (!m || !m[1]) throw new Error(`--fakes-listen must be host:port (port 0 for a free one), not ${listen}`);
  return { host: m[1].replace(/^\[|\]$/g, ''), port: Number(m[2]) };
}

function readBody(req: IncomingMessage): Promise<Buffer> {
  return new Promise((resolve, reject) => {
    const chunks: Buffer[] = [];
    req.on('data', (c: Buffer) => chunks.push(c));
    req.on('end', () => resolve(Buffer.concat(chunks)));
    req.on('error', reject);
  });
}
