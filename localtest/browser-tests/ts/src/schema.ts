// Validating test files with a standard JSON Schema 2020-12 validator, before anything runs.
import { readFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { Ajv2020, type ErrorObject } from 'ajv/dist/2020.js';

export const SPEC_DIR = process.env.BROWSER_TESTS_SPEC_DIR ?? path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', '..', 'spec');
export const BASE_SCHEMA_FILE = path.join(SPEC_DIR, 'test.schema.json');

export function loadBaseSchema(): Record<string, unknown> {
  return JSON.parse(readFileSync(BASE_SCHEMA_FILE, 'utf8')) as Record<string, unknown>;
}

export type Validate = (doc: unknown) => string[];

function format(errors: ErrorObject[] | null | undefined): string[] {
  // The if/then branches repeat each error as "must match then schema"; keep the specific ones.
  const specific = (errors ?? []).filter((e) => e.keyword !== 'if' && e.keyword !== 'oneOf' && e.keyword !== 'anyOf');
  let list = specific.length ? specific : (errors ?? []);
  // A failed oneOf branch ("must be string" for a document that is an object) is noise next to a deeper error.
  list = list.filter((e) => !list.some((o) => o !== e && o.instancePath.startsWith(`${e.instancePath}/`)));
  return [...new Set(list.map((e) => {
    const extra = e.keyword === 'additionalProperties' ? ` (${(e.params as { additionalProperty: string }).additionalProperty})`
      : e.keyword === 'unevaluatedProperties' ? ` (${(e.params as { unevaluatedProperty: string }).unevaluatedProperty})`
      : e.keyword === 'propertyNames' ? ` (${(e.params as { propertyName: string }).propertyName})`
      : e.keyword === 'enum' ? ` (${(e.params as { allowedValues: unknown[] }).allowedValues.slice(0, 8).join(', ')}${(e.params as { allowedValues: unknown[] }).allowedValues.length > 8 ? ', …' : ''})`
      : '';
    return `${e.instancePath || '/'} ${e.message}${extra}`;
  }))];
}

/** A validator for a schema; unknown keywords are ignored, as the JSON Schema specification says. */
export function compile(schema: Record<string, unknown>): Validate {
  const ajv = new Ajv2020({ allErrors: true, strict: false, validateFormats: false });
  const v = ajv.compile(schema);
  return (doc) => (v(doc) ? [] : format(v.errors));
}
