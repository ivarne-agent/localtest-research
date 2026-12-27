// Runs the language-neutral fixtures in ../../spec/fixtures. A C# port runs the same files.
import assert from 'node:assert/strict';
import { readdirSync, readFileSync } from 'node:fs';
import path from 'node:path';
import { describe, it } from 'node:test';
import { generateAppSchema } from '../src/appschema.ts';
import { compareDocuments, compareDocumentsExact } from '../src/compare.ts';
import { appEnvFor, describeRequest, FakeSet } from '../src/fakes.ts';
import { leaves, mergeDocuments, type Json } from '../src/document.ts';
import { indexedId, resolveField, type LayoutSet } from '../src/layout.ts';
import { planFill } from '../src/plan.ts';
import { compile, loadBaseSchema, SPEC_DIR } from '../src/schema.ts';
import { pickUserSelect } from '../src/steps/session.ts';
import { errorPathListed } from '../src/validation.ts';
import { xmlToJson } from '../src/xml.ts';

const FIX = path.join(SPEC_DIR, 'fixtures');
const load = (f: string) => JSON.parse(readFileSync(path.join(FIX, f), 'utf8'));

describe('merge', () => {
  for (const c of load('merge.json').cases) it(c.name, () => assert.deepEqual(mergeDocuments(c.base, c.patch), c.expected));
});

describe('leaves', () => {
  for (const c of load('leaves.json').cases) it(c.name, () => assert.deepEqual(leaves(c.document), c.expected));
});

describe('xml', () => {
  for (const c of load('xml.json').cases) it(c.name, () => assert.deepEqual(xmlToJson(c.xml), c.expected));
});

describe('compare', () => {
  for (const c of load('compare.json').cases) {
    it(c.name, () => {
      const expected: Json = c.expectedXml ? xmlToJson(c.expectedXml).value : c.expected;
      const actual: Json = c.actualXml ? xmlToJson(c.actualXml).value : c.actual;
      const cmp = c.mode === 'exact' ? compareDocumentsExact : compareDocuments;
      assert.deepEqual(cmp(expected, actual).map((m) => m.path), c.mismatches);
    });
  }
});

describe('resolve', () => {
  const f = load('resolve.json');
  const set = f.layoutSet as LayoutSet;
  for (const c of f.resolve) {
    it(c.name, () => {
      const got = resolveField(set, c.dataType, c.field).map((x) => ({
        componentId: x.componentId, page: x.page, groups: x.groups.map((g) => [g.groupId, g.field]), fillable: x.fillable,
        ...(x.tabs ? { tabs: x.tabs.map((tb) => [tb.tabsId, tb.tab]) } : {}),
      }));
      assert.deepEqual(got, c.expected);
    });
  }
  for (const c of f.plan) {
    it(`plan: ${c.name}`, () => {
      if (c.error) {
        assert.throws(() => planFill(set, c.dataType, c.document));
        return;
      }
      const p = planFill(set, c.dataType, c.document);
      assert.deepEqual(p.ops.map((o) => ({ path: o.path, component: o.candidates[0].componentId })), c.expected);
      assert.deepEqual(p.unfillable.map((u) => u.path).sort(), c.unfillable);
      if (c.deletions) assert.deepEqual(p.deletions.map((d) => ({ path: d.path, row: d.row ?? null })), c.deletions);
    });
  }
  for (const c of f.indexedId) it(`indexedId ${c.expected}`, () => assert.equal(indexedId(c.componentId, c.rows), c.expected));
});

describe('test schema', () => {
  const validate = compile(loadBaseSchema());
  for (const kind of ['valid', 'invalid']) {
    const dir = path.join(FIX, 'schema', kind);
    for (const f of readdirSync(dir)) {
      it(`${kind}: ${f}`, () => {
        const errors = validate(JSON.parse(readFileSync(path.join(dir, f), 'utf8')));
        if (kind === 'valid') assert.deepEqual(errors, []);
        else assert.ok(errors.length > 0, 'expected errors');
      });
    }
  }
  it('the committed test files are valid against the base schema', () => {
    const tests = path.join(SPEC_DIR, '..', 'tests');
    const walk = (d: string): string[] => readdirSync(d, { withFileTypes: true }).flatMap((e) =>
      e.isDirectory() ? (['files', 'expected'].includes(e.name) ? [] : walk(path.join(d, e.name)))
        : e.name.endsWith('.json') && !e.name.endsWith('.schema.json') ? [path.join(d, e.name)] : []);
    for (const f of [...walk(tests), ...walk(path.join(SPEC_DIR, '..', 'fakes', 'example', 'tests'))]) assert.deepEqual(validate(JSON.parse(readFileSync(f, 'utf8'))), [], f);
  });
});

describe('per-app schema', () => {
  const f = load('appschema.json');
  const gen = generateAppSchema(loadBaseSchema(), path.join(FIX, f.app));
  const validate = compile(gen.schema);
  for (const c of f.valid) it(`valid: ${c.name}`, () => assert.deepEqual(validate(c.test), []));
  for (const c of f.invalid) {
    it(`invalid: ${c.name}`, () => {
      const errors = validate(c.test);
      assert.ok(errors.some((e) => e.startsWith(`${c.errorAt} `)), `no error at ${c.errorAt}: ${errors.join('; ')}`);
    });
  }
  it('is deterministic', () => assert.equal(generateAppSchema(loadBaseSchema(), path.join(FIX, f.app)).text, gen.text));
});

describe('sign-in picker', () => {
  const html = '<select id="UserSelect"><option value="1337.501337">Sophie</option><option value="1337.500000">Sophie for DDG</option><option selected value="1001.510001">P</option></select>';
  it('self is the first party of the user', () => assert.equal(pickUserSelect(html, 1337, 'self'), '1337.501337'));
  it('a party the user can act for', () => assert.equal(pickUserSelect(html, 1337, 500000), '1337.500000'));
  it('a party the user cannot act for', () => assert.throws(() => pickUserSelect(html, 1001, '500000')));
  it('an unknown user', () => assert.throws(() => pickUserSelect(html, 42, 'self')));
});

describe('validation', () => {
  for (const c of load('validation.json').cases) {
    it(c.name, () => assert.equal(errorPathListed(c.listed, c.dataType, c.path, c.rowless), c.expected));
  }
});

import { pdfContains } from '../src/pdf.ts';
describe('pdf', () => {
  for (const c of load('pdf.json').cases) it(c.name, () => assert.equal(pdfContains(c.text, c.expected), c.result));
});

import { paymentFor } from '../src/steps/other.ts';
describe('payment', () => {
  for (const c of load('payment.json').cases) {
    it(c.name, () => assert.equal((paymentFor(c.payments, c.guid) as { paymentId?: string } | undefined)?.paymentId ?? null, c.expected));
  }
});

describe('fakes', () => {
  const f = load('fakes.json');
  for (const s of f.scenarios) {
    it(s.name, () => {
      const set = new FakeSet(s.fakes, FIX);
      for (const a of s.actions) {
        if (a.fake) {
          set.apply(a.fake.name, a.fake.routes, FIX);
          continue;
        }
        const r = set.handle(a.request.fake, a.request.method, a.request.url, {}, Buffer.alloc(0));
        const e = a.expect;
        assert.equal(r.status, e.status, `${a.request.method} ${a.request.url}: status`);
        if ('route' in e) assert.equal(set.requests.at(-1)!.route, e.route, `${a.request.method} ${a.request.url}: route`);
        if (e.contentType) assert.equal(r.headers['content-type'], e.contentType);
        for (const [k, v] of Object.entries(e.headers ?? {})) assert.equal(r.headers[k], v);
        if ('json' in e) assert.deepEqual(JSON.parse(r.body.toString('utf8')), e.json);
        if ('body' in e) assert.equal(r.body.toString('utf8'), e.body);
      }
      assert.deepEqual(set.undeclared().map(describeRequest), s.undeclared);
    });
  }
  for (const c of f.errors) {
    it(`error: ${c.name}`, () => {
      assert.throws(() => {
        const set = new FakeSet(c.fakes, FIX);
        if (c.fake) set.apply(c.fake.name, c.fake.routes, FIX);
      });
    });
  }
  for (const c of f.appEnv) it(`appEnv: ${c.name}`, () => assert.deepEqual(appEnvFor(c.fakes, c.addresses), c.expected));
});
