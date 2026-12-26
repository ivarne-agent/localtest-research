// fake: changes what a declared fake answers from this step on (spec/semantics.md, "fake").
import type { FakeResponseSpec } from '../fakes.ts';
import { registerStep, type Step } from '../registry.ts';
import { fail } from './common.ts';

interface FakeStep extends Step {
  name: string;
  routes: Record<string, FakeResponseSpec | null>;
}

registerStep<FakeStep>({
  type: 'fake',
  describe: (s) => `${s.name}: ${Object.entries(s.routes).map(([k, v]) => (v === null ? `-${k}` : k)).join(', ')}`,
  async run(s, ctx) {
    try {
      ctx.fakes.apply(s.name, s.routes, ctx.testDir);
    } catch (e) {
      fail((e as Error).message);
    }
  },
});
