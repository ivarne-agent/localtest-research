// signIn and instantiate.
import { AppApi } from '../api.ts';
import type { RunContext } from '../context.ts';
import { registerStep, type Step } from '../registry.ts';
import { createInstance, fail } from './common.ts';

interface SignInStep extends Step {
  userId: number;
  party?: 'self' | number | string;
  authenticationLevel?: number;
}

/** The start page's user picker lists `userId.partyId` for every party a test user can act for, the own party first. */
export function pickUserSelect(html: string, userId: number, party: 'self' | number | string | undefined): string {
  const values = [...html.matchAll(/<option[^>]*value="(\d+)\.(\d+)"/g)].map((m) => ({ user: Number(m[1]), party: m[2] }));
  const mine = values.filter((v) => v.user === userId);
  if (mine.length === 0) throw new Error(`user ${userId} is not a test user of the stack (the start page lists ${[...new Set(values.map((v) => v.user))].join(', ')})`);
  if (party === undefined || party === 'self') return `${userId}.${mine[0].party}`;
  const p = String(party);
  if (!mine.some((v) => v.party === p)) throw new Error(`user ${userId} cannot act for party ${p} (can: ${mine.map((v) => v.party).join(', ')})`);
  return `${userId}.${p}`;
}

registerStep<SignInStep>({
  type: 'signIn',
  describe: (s) => `user ${s.userId}, party ${s.party ?? 'self'}`,
  async run(s, ctx: RunContext) {
    await ctx.context.clearCookies();
    const start = await ctx.context.request.get(`${ctx.origin}/`);
    const select = pickUserSelect(await start.text(), s.userId, s.party);
    const level = String(s.authenticationLevel ?? 2);
    const r = await ctx.context.request.post(`${ctx.origin}/Home/LogInTestUser`, {
      form: { action: 'reauthenticate', UserSelect: select, AuthenticationLevel: level },
    });
    if (r.status() !== 204) fail(`sign-in answered ${r.status()}: ${(await r.text()).slice(0, 200)}`);
    const token = (await ctx.context.cookies()).find((c) => c.name === 'AltinnStudioRuntime')?.value;
    if (!token) fail('sign-in set no AltinnStudioRuntime cookie');
    const partyId = select.split('.')[1];
    ctx.user = { userId: s.userId, partyId, token, authenticationLevel: Number(level) };
    ctx.api = new AppApi(ctx.appBase, token);
    ctx.notes.push(`party ${partyId}`);
    // The next step opens the app as this user.
    await ctx.page.goto('about:blank');
  },
});

registerStep<Step>({
  type: 'instantiate',
  describe: () => 'new instance',
  async run(_s, ctx) {
    await createInstance(ctx);
  },
});
