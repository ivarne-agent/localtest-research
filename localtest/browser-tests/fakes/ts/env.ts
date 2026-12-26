// Prints the app's environment for its fakes as shell exports, for a runner that does not apply
// localtest.fakes.json yet (the prototype: eval it before `studioctl run`).
// node env.ts <localtest.fakes.json> --fakes <base> --origin <origin> --app <org/app> [--hook <Localtest.Fakes.Redirect.dll>]
import { readFileSync } from 'node:fs';
import { resolveEnvironment } from './fakes.ts';

const [file, ...rest] = process.argv.slice(2);
const opt = (name: string) => (rest.includes(name) ? rest[rest.indexOf(name) + 1] : undefined);
const env = resolveEnvironment(JSON.parse(readFileSync(file, 'utf8')), opt('--fakes')!, opt('--origin')!, opt('--app')!, opt('--hook'));
for (const [k, v] of Object.entries(env)) console.log(`export ${k}='${v.replaceAll("'", "'\\''")}'`);
