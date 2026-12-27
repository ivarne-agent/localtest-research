// The fake server over real HTTP, the pre-run check of a test's fakes, and how the app is started.
import assert from 'node:assert/strict';
import { existsSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { describe, it } from 'node:test';
import { AppLauncher, envKey, runArgs, type LaunchOptions } from '../src/applaunch.ts';
import { FakeSet } from '../src/fakes.ts';
import { FakeServer, parseFakePorts } from '../src/fakeserver.ts';
import { checkFakes, handOver } from '../src/runner.ts';
import { SPEC_DIR } from '../src/schema.ts';

const FIX = path.join(SPEC_DIR, 'fixtures');

describe('fake server', () => {
  it('serves each fake at a port of its own: a declared route, 501 for the rest, and records both', async () => {
    const server = new FakeServer({ host: '127.0.0.1' });
    const ports = await server.start(['skatt', 'other']);
    try {
      const base = `http://127.0.0.1:${ports.skatt}`;
      assert.notEqual(ports.skatt, ports.other);
      const between = await fetch(`${base}/x`);
      assert.equal(between.status, 501);
      assert.deepEqual(server.stray, ['GET skatt/x']);

      const set = new FakeSet({ skatt: { env: 'Skatt__BaseUrl', routes: { 'GET /api/v1/person/*': { file: 'fakes/person.json' } } } }, FIX);
      server.current = set;
      // A root-relative path: the fake's address has no path of its own.
      const ok = await fetch(`${base}/api/v1/person/123`);
      assert.equal(ok.status, 200);
      assert.equal(ok.headers.get('content-type'), 'application/json');
      assert.deepEqual(await ok.json(), { name: 'Kari Nordmann', born: '1990-05-17' });

      const posted = await fetch(`${base}/api/v1/innsending`, { method: 'POST', body: '{"a":1}', headers: { 'content-type': 'application/json' } });
      assert.equal(posted.status, 501);
      const problem = await posted.json() as { detail: string };
      assert.match(problem.detail, /POST \/api\/v1\/innsending/);

      // A fake another test declares: undeclared for this one.
      assert.equal((await fetch(`http://127.0.0.1:${ports.other}/y`)).status, 501);

      assert.deepEqual(set.requests.map((r) => [r.fake, r.method, r.path, r.route, r.status]), [
        ['skatt', 'GET', '/api/v1/person/123', 'GET /api/v1/person/*', 200],
        ['skatt', 'POST', '/api/v1/innsending', null, 501],
        ['other', 'GET', '/y', null, 501],
      ]);
      assert.equal(set.requests[1].body, '{"a":1}');
      assert.equal(set.requests[1].headers['content-type'], 'application/json');
    } finally {
      await server.stop();
    }
  });

  it('listens on the ports it is given', async () => {
    const probe = new FakeServer({ host: '127.0.0.1' });
    const { free } = await probe.start(['free']);
    await probe.stop();
    const server = new FakeServer({ host: '127.0.0.1', ports: { reg: free } });
    try {
      assert.deepEqual(await server.start(['reg']), { reg: free });
    } finally {
      await server.stop();
    }
  });

  it('parses --fake-port', () => {
    assert.deepEqual(parseFakePorts(['reg=8001', 'employer-registry=8002']), { reg: 8001, 'employer-registry': 8002 });
    assert.deepEqual(parseFakePorts(undefined), {});
    assert.throws(() => parseFakePorts(['reg:8001']));
    assert.throws(() => parseFakePorts(['Reg=1']));
    assert.throws(() => parseFakePorts(['reg=70000']));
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

describe('hand-over to a caller that starts the app', () => {
  it('writes where the fakes listen, then waits for app-started', async () => {
    const dir = mkdtempSync(path.join(tmpdir(), 'control-'));
    try {
      let done = false;
      const waiting = handOver(dir, { reg: 8001 }, () => undefined).then(() => { done = true; });
      await new Promise((r) => setTimeout(r, 50));
      assert.deepEqual(JSON.parse(readFileSync(path.join(dir, 'fakes-listening.json'), 'utf8')), { reg: 8001 });
      assert.equal(done, false);
      writeFileSync(path.join(dir, 'app-started'), '');
      await waiting;
      assert.equal(done, true);
      assert.ok(existsSync(path.join(dir, 'app-started')));
    } finally {
      rmSync(dir, { recursive: true, force: true });
    }
  });
});
