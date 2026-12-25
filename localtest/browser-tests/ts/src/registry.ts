// Step handlers, keyed by the step's `type`. A new step type is a new handler registered here and a new branch in
// ../../spec/test.schema.json; handlers reach the frontend only through ctx.driver.
import type { RunContext } from './context.ts';

export interface Step {
  type: string;
  comment?: string;
  [key: string]: unknown;
}

export interface StepHandler<S extends Step = Step> {
  type: string;
  /** One line describing the step, for the result output. */
  describe(step: S): string;
  run(step: S, ctx: RunContext): Promise<void>;
}

const handlers = new Map<string, StepHandler>();

export function registerStep<S extends Step>(h: StepHandler<S>): void {
  if (handlers.has(h.type)) throw new Error(`step type ${h.type} is registered twice`);
  handlers.set(h.type, h as unknown as StepHandler);
}

export function handlerFor(type: string): StepHandler {
  const h = handlers.get(type);
  if (!h) throw new Error(`no handler for step type ${type}; known: ${[...handlers.keys()].join(', ')}`);
  return h;
}

export function registeredTypes(): string[] {
  return [...handlers.keys()];
}
