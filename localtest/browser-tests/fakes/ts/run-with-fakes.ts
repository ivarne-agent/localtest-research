// Prototype glue, until the browser-test runner has a `fake` step and `expect.requests` of its own: runs a test that
// starts with `fake` steps and ends with `expect` steps that hold only `requests`, by
//   1. resetting the app's fakes and declaring each leading `fake` step's routes,
//   2. running the steps in between with the unchanged browser-test runner (a copy of the test without the fake steps,
//      written beside it so that its relative paths and `$schema` resolve, removed afterwards),
//   3. waiting for the trailing `requests` expectations, and failing on any request no route answered.
// A `fake` step or `requests` anywhere else is refused: that needs the runner itself (README, "Integration").
//
// node run-with-fakes.ts --fakes <base> --runner <browser-tests/ts> [--timeout <s>] <test.json>... -- [runner options]
import { spawnSync } from 'node:child_process';
import { readFileSync, rmSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import {
  FakesClient,
  type FakeStep,
  type RequestExpectation,
  routesForWire,
  unmatchedRequests,
  waitForRequests,
} from './fakes.ts';

interface Step {
  type: string;
  [k: string]: unknown;
}

function parseArgs(argv: string[]) {
  const sep = argv.indexOf('--');
  const own = sep >= 0 ? argv.slice(0, sep) : argv;
  const runnerArgs = sep >= 0 ? argv.slice(sep + 1) : [];
  let fakes = '';
  let runner = '';
  let timeout = 30;
  const tests: string[] = [];
  for (let i = 0; i < own.length; i++) {
    if (own[i] === '--fakes') fakes = own[++i];
    else if (own[i] === '--runner') runner = own[++i];
    else if (own[i] === '--timeout') timeout = Number(own[++i]);
    else if (!own[i].endsWith('.schema.json') && !path.basename(own[i]).startsWith('.')) tests.push(own[i]);
  }
  if (!fakes || !runner || tests.length === 0) {
    console.error('usage: run-with-fakes.ts --fakes <base> --runner <browser-tests/ts> [--timeout <s>] <test.json>... -- [runner options]');
    process.exit(2);
  }
  return { fakes, runner, timeout, tests, runnerArgs };
}

async function runOne(file: string, o: ReturnType<typeof parseArgs>): Promise<boolean> {
  const test = JSON.parse(readFileSync(file, 'utf8')) as { app: string; name: string; steps: Step[] };
  const steps = test.steps;
  let first = 0;
  while (first < steps.length && steps[first].type === 'fake') first++;
  let last = steps.length;
  while (last > first && steps[last - 1].type === 'expect' && Object.keys(steps[last - 1]).every((k) => ['type', 'comment', 'requests'].includes(k))) last--;
  const middle = steps.slice(first, last);
  if (middle.some((s) => s.type === 'fake' || (s.expect as Record<string, unknown> | undefined)?.requests || s.requests)) {
    console.error(`${file}: a fake step or requests in the middle of a test needs the runner's own support`);
    return false;
  }
  const client = new FakesClient(o.fakes, test.app);
  console.log(`# ${test.name}`);
  await client.reset();
  for (const s of steps.slice(0, first) as unknown as FakeStep[]) {
    await client.setRoutes(s.service, routesForWire(s.routes, path.dirname(file)));
    console.log(`  fake   ${s.service}: ${s.routes.length} route(s) at ${client.serviceUrl(s.service)}`);
  }
  const copy = path.join(path.dirname(file), `.${path.basename(file, '.json')}.without-fakes.json`);
  writeFileSync(copy, JSON.stringify({ ...test, steps: middle }, null, 2));
  try {
    const r = spawnSync(process.execPath, [path.join(o.runner, 'src/cli.ts'), 'run', copy, ...o.runnerArgs], { stdio: 'inherit', cwd: o.runner });
    if (r.status !== 0) {
      console.log(`  FAIL   the browser steps (exit ${r.status}${r.error ? `: ${r.error.message}` : ''})`);
      return false;
    }
  } finally {
    rmSync(copy, { force: true });
  }
  const expected = steps.slice(last).flatMap((s) => (s.requests as RequestExpectation[]) ?? []);
  const { failures, recorded } = await waitForRequests(client, expected, o.timeout * 1000);
  const all = [...failures, ...unmatchedRequests(recorded)];
  for (const r of recorded) {
    console.log(`  seen   ${r.method} ${r.service}${r.path} -> ${r.status}${r.tokenClaims ? ` (bearer scope '${(r.tokenClaims as Record<string, unknown>).scope}')` : ''}`);
  }
  if (all.length) {
    for (const f of all) console.log(`  FAIL   ${f}`);
    return false;
  }
  console.log(`  ok     ${expected.length} request expectation(s), no unmatched request`);
  return true;
}

const o = parseArgs(process.argv.slice(2));
let failed = 0;
for (const t of o.tests) if (!(await runOne(path.resolve(t), o))) failed++;
console.log(`${o.tests.length - failed} passed, ${failed} failed`);
process.exit(failed ? 1 : 0);
