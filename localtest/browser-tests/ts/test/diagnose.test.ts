// explainForbidden against a fake stack: the answers of the localtest endpoints (invented apps and users).
import assert from 'node:assert/strict';
import { describe, it } from 'node:test';
import { explainForbidden, type FetchLike } from '../src/diagnose.ts';

function fakeStack(answers: Record<string, unknown>, seen: string[] = []): FetchLike {
  return async (url) => {
    seen.push(url);
    const key = Object.keys(answers).find((k) => url.includes(k));
    if (!key) return { ok: false, status: 404, text: async () => '' };
    return { ok: true, status: 200, text: async () => JSON.stringify(answers[key]) };
  };
}

const O = 'http://local.altinn.cloud:8000';

describe('explainForbidden', () => {
  it('names the provisioning, the register warning for the app and the PDP decision', async () => {
    const seen: string[] = [];
    const lines = await explainForbidden(
      O,
      'ttd/some-app',
      1234,
      '1234',
      3,
      fakeStack(
        {
          '/localtest/api/apps': [
            {
              org: 'ttd',
              app: 'some-app',
              provisioning: { state: 'succeeded', at: '2026-12-26T22:09:54Z', result: { warnings: ['Access Management did not import user 1234'] } },
            },
          ],
          '/register/api/localtest/apps': {
            warnings: ['app ttd/some-app: organisation 991825827 is party 7100 here and party 500006 in the seed', 'app ttd/other: x'],
            conflicts: [],
          },
          '/authorization/api/localtest/decision': { response: [{ decision: 'NotApplicable' }] },
        },
        seen,
      ),
    );
    assert.equal(lines[0], 'front door: provisioned at 2026-12-26T22:09:54Z');
    assert.equal(lines[1], 'provisioning warning: Access Management did not import user 1234');
    assert.match(lines[2], /^register warning: app ttd\/some-app: organisation 991825827/);
    assert.equal(lines.length, 4, 'the other app\'s warning is left out');
    assert.match(lines[3], /^PDP: NotApplicable for user 1234 on party 1234 \(no rule/);
    const decision = new URL(seen[2]);
    assert.equal(decision.searchParams.get('action'), 'instantiate');
    assert.equal(decision.searchParams.get('org'), 'ttd');
    assert.equal(decision.searchParams.get('authenticationLevel'), '3');
  });

  it('says when the app is still being provisioned or its provisioning failed', async () => {
    const pending = await explainForbidden(O, 'ttd/a', 1337, '501337', undefined, fakeStack({ '/localtest/api/apps': [{ org: 'ttd', app: 'a', provisioning: null }] }));
    assert.equal(pending[0], 'front door: the app is registered and still being provisioned');
    const failed = await explainForbidden(
      O,
      'ttd/a',
      1337,
      '501337',
      undefined,
      fakeStack({ '/localtest/api/apps': [{ org: 'ttd', app: 'a', provisioning: { state: 'failed', error: 'POST x returned 409: y' } }] }),
    );
    assert.equal(failed[0], 'front door: provisioning failed: POST x returned 409: y');
  });

  it('never throws when the endpoints do not answer', async () => {
    const lines = await explainForbidden(O, 'ttd/a', 1, '1', 2, async () => {
      throw new Error('connection refused');
    });
    assert.equal(lines.length, 3);
    assert.match(lines[0], /failed: connection refused/);
  });
});
