// The fake server over real HTTP, the pre-run check of a test's fakes, and how the app is started.
import assert from 'node:assert/strict';
import path from 'node:path';
import { describe, it } from 'node:test';
import { AppLauncher, envKey, runArgs, type LaunchOptions } from '../src/applaunch.ts';
import { FakeSet } from '../src/fakes.ts';
import { FakeServer, parseListen } from '../src/fakeserver.ts';
import { checkFakes } from '../src/runner.ts';
import { SPEC_DIR } from '../src/schema.ts';

const FIX = path.join(SPEC_DIR, 'fixtures');

describe('fake server', () => {
  it('answers a declared route, refuses the rest with 501, and records both', async () => {
    const server = new FakeServer({ listen: '127.0.0.1:0' });
    const { port } = await server.start();
    try {
      const base = `http://127.0.0.1:${port}`;
      const between = await fetch(`${base}/skatt/x`);
      assert.equal(between.status, 501);
      assert.deepEqual(server.stray, ['GET /skatt/x']);

      const set = new FakeSet({ skatt: { env: 'Skatt__BaseUrl', routes: { 'GET /api/v1/person/*': { file: 'fakes/person.json' } } } }, FIX);
      server.current = set;
      const ok = await fetch(`${base}/skatt/api/v1/person/123`);
      assert.equal(ok.status, 200);
      assert.equal(ok.headers.get('content-type'), 'application/json');
      assert.deepEqual(await ok.json(), { name: 'Kari Nordmann', born: '1990-05-17' });

      const posted = await fetch(`${base}/skatt/api/v1/innsending`, { method: 'POST', body: '{"a":1}', headers: { 'content-type': 'application/json' } });
      assert.equal(posted.status, 501);
      const problem = await posted.json() as { detail: string };
      assert.match(problem.detail, /POST \/api\/v1\/innsending/);

      assert.deepEqual(set.requests.map((r) => [r.method, r.path, r.route, r.status]), [
        ['GET', '/api/v1/person/123', 'GET /api/v1/person/*', 200],
        ['POST', '/api/v1/innsending', null, 501],
      ]);
      assert.equal(set.requests[1].body, '{"a":1}');
      assert.equal(set.requests[1].headers['content-type'], 'application/json');
    } finally {
      await server.stop();
    }
  });

  it('parses host:port', () => {
    assert.deepEqual(parseListen('0.0.0.0:8080'), { host: '0.0.0.0', port: 8080 });
    assert.deepEqual(parseListen('[::1]:0'), { host: '::1', port: 0 });
    assert.throws(() => parseListen('8080'));
  });
});

describe('checkFakes (before the app starts)', () => {
  const doc = (fakes: unknown, steps: unknown[] = []) => ({ name: 'n', app: 'ttd/a', fakes, steps } as never);
  it('passes a test whose fake steps name declared fakes', () => {
    assert.deepEqual(checkFakes(doc({ reg: { env: 'Reg__BaseUrl' } }, [{ type: 'fake', name: 'reg', routes: { 'GET /x': {} } }]), FIX), []);
  });
  it('names the step of an undeclared fake', () => {
    const errors = checkFakes(doc({ reg: { env: 'Reg__BaseUrl' } }, [{ type: 'signIn' }, { type: 'fake', name: 'skatt', routes: { 'GET /x': {} } }]), FIX);
    assert.equal(errors.length, 1);
    assert.match(errors[0], /^\/steps\/1 fake skatt is not declared/);
  });
  it('refuses a missing response file and two fakes on one variable', () => {
    assert.match(checkFakes(doc({ reg: { env: 'R', routes: { 'GET /x': { file: 'nope.json' } } } }), FIX)[0], /nope\.json not found/);
    assert.match(checkFakes(doc({ a: { env: 'R' }, b: { env: 'R' } }), FIX)[0], /two fakes set R/);
  });
});

describe('starting the app', () => {
  const opts: LaunchOptions = {
    appDir: '/apps/a', mode: 'container', runtimeVersion: '9', extraEnv: { X: 'extra', Reg__BaseUrl: 'overridden' },
    startupTimeoutS: 90, studioctl: 'studioctl', log: () => undefined,
  };
  it('runs studioctl detached with the fakes last, so they win over --app-env', () => {
    assert.deepEqual(runArgs(opts, { Reg__BaseUrl: 'http://h:1/reg/' }, true), [
      'run', '-p', '/apps/a', '-d', '--json', '--mode', 'container', '--runtime-version', '9', '--startup-timeout', '90s',
      '--skip-build', '--env', 'Reg__BaseUrl=http://h:1/reg/', '--env', 'X=extra',
    ]);
  });
  it('runs a prebuilt image without building', () => {
    const args = runArgs({ ...opts, image: 'localhost/a:dev', runtimeVersion: undefined, startupTimeoutS: undefined, extraEnv: {} }, {}, false);
    assert.deepEqual(args, ['run', '-p', '/apps/a', '-d', '--json', '--mode', 'container', '--image-tag', 'localhost/a:dev', '--skip-build']);
  });
  it('treats environments with the same keys and values as one start', () => {
    assert.equal(envKey({ a: '1', b: '2' }), envKey({ b: '2', a: '1' }));
    assert.notEqual(envKey({ a: '1' }), envKey({}));
  });
  it('refuses an app that runs but was not started by the run', async () => {
    const launcher = new AppLauncher(opts, async () => true);
    await assert.rejects(launcher.ensure('ttd/a', {}), /already running and was not started by this run/);
  });
});
