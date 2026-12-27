#!/usr/bin/env node
// altinn-browser-test run <test.json|dir>... [options]
// altinn-browser-test schema --app-dir <app> --out <tests dir>
import { mkdirSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { parseArgs } from 'node:util';
import { APP_SCHEMA_FILE, generateAppSchema } from './appschema.ts';
import { parseFakePorts } from './fakeserver.ts';
import { runTests } from './runner.ts';
import { loadBaseSchema } from './schema.ts';
import { discoverOrigin } from './stack.ts';

const USAGE = `usage:
  run <test.json|dir>... --app-dir <app checkout> [--app-mode process|container [--app-image <tag>]] [--runtime-version N]
      [--app-env KEY=VALUE]... [--app-startup-timeout <seconds>] [--fakes-listen <host>] [--fake-port NAME=PORT]...
      [--base-url <origin>] [--frontend-version <v>] [--driver v9|v8] [--timeout <seconds>] [--artifacts <dir>]
      [--browser-path <chromium>] [--headed] [--ignore-https-errors] [--check-schema] [--report <file.json>]
  run <test.json|dir>... --app-running [--app-dir <app checkout>] [--fake-port NAME=PORT]... [--control-dir <dir>]
      [--schema-out <file>] [...]
  schema --app-dir <app checkout> --out <dir>

The runner starts the app with studioctl (and stops it), with each test's fakes in its environment;
--app-running tests an app that runs already: only the fakes given by --fake-port are served (the caller started the
app with each fake's variable at that port, as 'studioctl app test' does); a test declaring another fake fails.
The origin is --base-url, else LOCALTEST_ORIGIN, else 'studioctl env status -json'.`;

function parseEnv(list: string[] | undefined): Record<string, string> {
  const out: Record<string, string> = {};
  for (const e of list ?? []) {
    const i = e.indexOf('=');
    if (i < 1) throw new Error(`--app-env must be KEY=VALUE, not ${e}`);
    out[e.slice(0, i)] = e.slice(i + 1);
  }
  return out;
}

async function main(argv: string[]): Promise<number> {
  const [cmd, ...rest] = argv;
  const { values, positionals } = parseArgs({
    args: rest,
    allowPositionals: true,
    options: {
      'base-url': { type: 'string' },
      'app-dir': { type: 'string' },
      'frontend-version': { type: 'string' },
      driver: { type: 'string' },
      timeout: { type: 'string', default: '30' },
      artifacts: { type: 'string', default: 'test-results' },
      'browser-path': { type: 'string' },
      headed: { type: 'boolean', default: false },
      'ignore-https-errors': { type: 'boolean', default: false },
      'check-schema': { type: 'boolean', default: false },
      report: { type: 'string' },
      out: { type: 'string' },
      'app-running': { type: 'boolean', default: false },
      'app-mode': { type: 'string', default: 'process' },
      'runtime-version': { type: 'string' },
      'app-image': { type: 'string' },
      'app-env': { type: 'string', multiple: true },
      'app-startup-timeout': { type: 'string' },
      'fakes-listen': { type: 'string' },
      'fake-port': { type: 'string', multiple: true },
      'control-dir': { type: 'string' },
      'schema-out': { type: 'string' },
      help: { type: 'boolean', short: 'h' },
    },
  });
  if (values.help || !cmd) {
    console.log(USAGE);
    return cmd ? 0 : 2;
  }
  if (cmd === 'schema') {
    if (!values['app-dir'] || !values.out) {
      console.error(USAGE);
      return 2;
    }
    const gen = generateAppSchema(loadBaseSchema(), values['app-dir']);
    mkdirSync(values.out, { recursive: true });
    const f = path.join(values.out, APP_SCHEMA_FILE);
    writeFileSync(f, gen.text);
    for (const n of gen.notes) console.log(`note: ${n}`);
    console.log(`wrote ${f}`);
    return 0;
  }
  if (cmd !== 'run' || positionals.length === 0) {
    console.error(USAGE);
    return 2;
  }
  const appMode = values['app-mode'];
  if (appMode !== 'process' && appMode !== 'container') {
    console.error(`--app-mode must be process or container, not ${appMode}`);
    return 2;
  }
  if (values['app-image'] && appMode !== 'container') {
    console.error('--app-image needs --app-mode container');
    return 2;
  }
  if (!values['app-running'] && !values['app-dir']) {
    console.error('the runner starts the app: pass --app-dir <app checkout>, or --app-running to test an app that runs already\n');
    console.error(USAGE);
    return 2;
  }
  const { origin, how } = discoverOrigin(values['base-url']);
  console.log(`stack: ${origin} (from ${how})`);
  const results = await runTests({
    paths: positionals,
    origin,
    appDir: values['app-dir'],
    frontendVersion: values['frontend-version'],
    driver: values.driver,
    timeoutMs: Number(values.timeout) * 1000,
    artifactsDir: path.resolve(values.artifacts!),
    browserPath: values['browser-path'],
    headed: values.headed!,
    ignoreHttpsErrors: values['ignore-https-errors'],
    schemaMode: values['check-schema'] ? 'check' : 'write',
    appRunning: values['app-running'],
    appMode,
    runtimeVersion: values['runtime-version'],
    appImage: values['app-image'],
    appEnv: parseEnv(values['app-env']),
    appStartupTimeoutS: values['app-startup-timeout'] ? Number(values['app-startup-timeout']) : undefined,
    fakesListen: values['fakes-listen'],
    fakePorts: parseFakePorts(values['fake-port']),
    controlDir: values['control-dir'],
    schemaOut: values['schema-out'],
    log: (l) => console.log(l),
  });
  const failed = results.filter((r) => !r.ok);
  console.log(`\n${results.length - failed.length} passed, ${failed.length} failed`);
  if (values.report) writeFileSync(values.report, `${JSON.stringify({ origin, results }, null, 2)}\n`);
  return failed.length ? 1 : 0;
}

main(process.argv.slice(2)).then(
  (code) => process.exit(code),
  (e) => {
    console.error(`error: ${(e as Error).message}`);
    process.exit(2);
  },
);
