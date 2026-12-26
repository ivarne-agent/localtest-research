// Why the stack refused an instantiation: what the stack itself says about the app and the user, read from the
// localtest endpoints (all anonymous), so a 403 names its cause instead of leaving the tester to guess.
// Found 2026-12-26 (TODO.md task 76): a 403 on the first instantiation was taken for a race with the app's
// provisioning; it was an app whose test data Access Management could not import, so the user had no roles.

export type FetchLike = (url: string) => Promise<{ ok: boolean; status: number; text(): Promise<string> }>;

interface FrontDoorApp {
  org: string;
  app: string;
  provisioning?: { state?: string; at?: string; error?: string | null; result?: { warnings?: string[] } | null } | null;
}

interface RegisterState {
  conflicts?: string[];
  warnings?: string[];
}

async function json<T>(fetchFn: FetchLike, url: string): Promise<T | string> {
  try {
    const r = await fetchFn(url);
    const text = await r.text();
    if (!r.ok) return `answered ${r.status}`;
    return JSON.parse(text) as T;
  } catch (e) {
    return `failed: ${(e as Error).message}`;
  }
}

/**
 * Lines that explain a refused instantiation of `appId` (`org/app`) for the user acting for the party: the front door's
 * provisioning of the app, the Register's warnings and conflicts for the app's test data, and the PDP's decision for
 * `instantiate` as the localtest decision helper builds the app's request. Never throws.
 */
export async function explainForbidden(
  origin: string,
  appId: string,
  userId: number,
  partyId: string,
  authenticationLevel: number | undefined,
  fetchFn: FetchLike = fetch,
): Promise<string[]> {
  const [org, app] = appId.split('/');
  const lines: string[] = [];

  const apps = await json<FrontDoorApp[]>(fetchFn, `${origin}/localtest/api/apps`);
  if (typeof apps === 'string') {
    lines.push(`front door: GET localtest/api/apps ${apps}`);
  } else {
    const entry = apps.find((a) => a.org === org && a.app === app);
    const p = entry?.provisioning;
    if (!entry) lines.push('front door: the app is not registered (no runner has provisioned it)');
    else if (!p) lines.push('front door: the app is registered and still being provisioned');
    else if (p.state !== 'succeeded') lines.push(`front door: provisioning ${p.state}: ${p.error ?? ''}`.trim());
    else lines.push(`front door: provisioned at ${p.at}`);
    for (const w of p?.result?.warnings ?? []) lines.push(`provisioning warning: ${w}`);
  }

  const register = await json<RegisterState>(fetchFn, `${origin}/register/api/localtest/apps`);
  if (typeof register === 'string') {
    lines.push(`register: GET register/api/localtest/apps ${register}`);
  } else {
    const mine = (m: string) => m.startsWith(`app ${appId}:`);
    for (const w of (register.warnings ?? []).filter(mine)) lines.push(`register warning: ${w}`);
    for (const c of (register.conflicts ?? []).filter(mine)) lines.push(`register conflict: ${c}`);
  }

  const q = new URLSearchParams({ userId: String(userId), partyId, org, app, action: 'instantiate' });
  if (authenticationLevel !== undefined) q.set('authenticationLevel', String(authenticationLevel));
  const decision = await json<{ response?: { decision?: string }[] }>(fetchFn, `${origin}/authorization/api/localtest/decision?${q}`);
  if (typeof decision === 'string') {
    lines.push(`PDP: the decision helper ${decision}`);
  } else {
    const d = decision.response?.[0]?.decision ?? 'no decision';
    const hint =
      d === 'NotApplicable'
        ? ' (no rule of the policy matched: the user has none of the roles or access packages the policy names for this party)'
        : '';
    lines.push(`PDP: ${d} for user ${userId} on party ${partyId}${hint}`);
  }
  return lines;
}
