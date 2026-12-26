// node --test test/  (from fakes/ts): the shared fixtures, ../spec/fixtures/matching.json.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { checkRequests, jsonContains, pathMatches, resolveEnvironment, routesForWire, unmatchedRequests } from '../fakes.ts';

const fx = JSON.parse(readFileSync(new URL('../../spec/fixtures/matching.json', import.meta.url), 'utf8'));

test('paths', () => {
  for (const c of fx.paths) assert.equal(pathMatches(c.pattern, c.path), c.matches, `${c.pattern} ~ ${c.path}`);
});

test('bodies', () => {
  for (const c of fx.bodies) assert.equal(jsonContains(c.actual, c.expected), c.contains, JSON.stringify(c));
});

test('requests', () => {
  for (const c of fx.requests.cases) {
    const failures = checkRequests([c.expect], fx.requests.recorded);
    assert.equal(failures.length === 0, c.ok, `${JSON.stringify(c.expect)}: ${failures.join('; ')}`);
  }
  assert.equal(unmatchedRequests(fx.requests.recorded).length, fx.requests.unmatched);
});

test('a failure names what the service got', () => {
  const [f] = checkRequests([{ service: 'employer-registry', path: '/employers/Skatt' }], fx.requests.recorded);
  assert.match(f, /the service got: GET \/employers\/Digdir, GET \/employers\/Ukjent%20AS/);
});

test('environment', () => {
  const env = resolveEnvironment(
    {
      settings: { 'Registry:BaseUrl': '{{fake:registry}}api/', 'Api:Key': 'fake-key', 'Back:Url': '{{origin}}/x' },
      redirects: { 'https://audit.example.invalid/': '{{fake:audit}}' },
    },
    'http://127.0.0.1:5000/',
    'http://local.altinn.cloud:8000',
    'ttd/app',
    '/hooks/Localtest.Fakes.Redirect.dll',
  );
  assert.deepEqual(env, {
    Registry__BaseUrl: 'http://127.0.0.1:5000/localtest/fakes/ttd/app/registry/api/',
    Api__Key: 'fake-key',
    Back__Url: 'http://local.altinn.cloud:8000/x',
    DOTNET_STARTUP_HOOKS: '/hooks/Localtest.Fakes.Redirect.dll',
    LOCALTEST_FAKES_REDIRECTS: '{"https://audit.example.invalid/":"http://127.0.0.1:5000/localtest/fakes/ttd/app/audit/"}',
  });
  assert.throws(() => resolveEnvironment({ settings: { A: '{{nope}}' } }, 'x', 'y', 'ttd/app'), /unknown placeholder/);
  assert.throws(() => resolveEnvironment({ redirects: { 'https://a/': 'b' } }, 'x', 'y', 'ttd/app'), /startup hook/);
});

test('a response file becomes base64 with its content type', () => {
  const [r] = routesForWire([{ respond: { file: 'matching.json' } }], new URL('../../spec/fixtures/', import.meta.url).pathname);
  assert.equal(r.respond?.contentType, 'application/json');
  assert.ok(r.respond?.base64 && !('file' in r.respond));
});
