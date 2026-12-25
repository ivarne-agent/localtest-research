// Finding the stack's public origin. Nothing here knows a port: the origin is given, or a runner says where it is.
import { execFileSync } from 'node:child_process';

export interface OriginResult {
  origin: string;
  how: string;
}

function findUrl(v: unknown): string | undefined {
  if (v && typeof v === 'object') {
    const o = v as Record<string, unknown>;
    if (typeof o.url === 'string' && /^https?:\/\//.test(o.url)) return o.url;
    for (const x of Object.values(o)) {
      const u = findUrl(x);
      if (u) return u;
    }
  }
  return undefined;
}

/**
 * In order: --base-url; LOCALTEST_ORIGIN (what the smoke tests read, and what an Aspire AppHost or a CI job can set);
 * `studioctl env status -json` (the studioctl named by STUDIOCTL, else the one on PATH, honouring STUDIOCTL_HOME).
 */
export function discoverOrigin(baseUrl: string | undefined, env: NodeJS.ProcessEnv = process.env): OriginResult {
  if (baseUrl) {
    if (!/^https?:\/\/[^/]+\/?$/.test(baseUrl)) throw new Error(`--base-url must be an origin such as http://host:port, not ${baseUrl}`);
    return { origin: baseUrl.replace(/\/$/, ''), how: '--base-url' };
  }
  if (env.LOCALTEST_ORIGIN) return { origin: env.LOCALTEST_ORIGIN.replace(/\/$/, ''), how: 'LOCALTEST_ORIGIN' };
  const bin = env.STUDIOCTL || 'studioctl';
  let out: string;
  try {
    out = execFileSync(bin, ['env', 'status', '-json'], { encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'], timeout: 30000 });
  } catch (e) {
    throw new Error(
      `no stack origin: pass --base-url or set LOCALTEST_ORIGIN (under Aspire: the front door's URL in the dashboard); ` +
        `'${bin} env status -json' failed: ${(e as Error).message.split('\n')[0]}`,
    );
  }
  let parsed: unknown;
  try {
    parsed = JSON.parse(out);
  } catch {
    throw new Error(`'${bin} env status -json' did not print JSON: ${out.slice(0, 200)}`);
  }
  const running = (parsed as { running?: boolean }).running;
  const url = findUrl(parsed);
  if (!url || running === false) {
    throw new Error(`studioctl reports no running environment; start one (studioctl env up) or pass --base-url`);
  }
  return { origin: url.replace(/\/$/, ''), how: `${bin} env status` };
}
