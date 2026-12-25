// Comparing an expected document with a stored one (../../spec/semantics.md, "Comparing documents").
import { isObject, type Json } from './document.ts';

export interface Mismatch {
  path: string;
  expected: Json | undefined;
  actual: Json | undefined;
  reason: string;
}

const DECIMAL = /^[+-]?(\d+(\.\d*)?|\.\d+)([eE][+-]?\d+)?$/;
const DATE_ONLY = /^(\d{4}-\d{2}-\d{2})$/;
const DATE_TIME_MIDNIGHT = /^(\d{4}-\d{2}-\d{2})T00:00(:00(\.0+)?)?(Z|[+-]00:?00)?$/;

export function isEmpty(v: Json | undefined): boolean {
  return v === undefined || v === null || v === '' || (Array.isArray(v) && v.length === 0);
}

function asNumber(v: Json | undefined): number | undefined {
  if (typeof v === 'number') return v;
  if (typeof v === 'string' && DECIMAL.test(v.trim())) return Number(v.trim());
  return undefined;
}

function asBoolean(v: Json | undefined): boolean | undefined {
  if (typeof v === 'boolean') return v;
  if (v === 'true') return true;
  if (v === 'false') return false;
  return undefined;
}

function asDate(v: Json | undefined): string | undefined {
  if (typeof v !== 'string') return undefined;
  return DATE_ONLY.exec(v)?.[1] ?? DATE_TIME_MIDNIGHT.exec(v)?.[1];
}

/** Two leaf values are equal after the normalisation rules: empty, number, boolean, date, then exact text. */
export function leafEqual(expected: Json | undefined, actual: Json | undefined): boolean {
  if (isEmpty(expected) || isEmpty(actual)) return isEmpty(expected) && isEmpty(actual);
  if (typeof expected === 'boolean' || typeof actual === 'boolean') {
    const a = asBoolean(expected), b = asBoolean(actual);
    return a !== undefined && a === b;
  }
  const na = asNumber(expected), nb = asNumber(actual);
  if (na !== undefined && nb !== undefined) return na === nb;
  const da = asDate(expected), db = asDate(actual);
  if (da !== undefined && db !== undefined) return da === db;
  return typeof expected === typeof actual ? expected === actual : String(expected) === String(actual);
}

function show(v: Json | undefined): string {
  return v === undefined ? 'missing' : JSON.stringify(v);
}

/**
 * Every field of `expected` must equal the same field of `actual`; fields only in `actual` are ignored. Lists compare
 * index by index and must have the same length; a non-list equals a list holding just it (XML cannot tell them apart).
 */
export function compareDocuments(expected: Json | undefined, actual: Json | undefined, path = ''): Mismatch[] {
  if (isObject(expected)) {
    if (Array.isArray(actual) && actual.length === 1) return compareDocuments(expected, actual[0], path);
    if (actual !== undefined && actual !== null && !isObject(actual)) {
      return [{ path, expected, actual, reason: `expected an object, stored ${show(actual)}` }];
    }
    const a = isObject(actual) ? actual : {};
    return Object.entries(expected).flatMap(([k, v]) => compareDocuments(v, a[k], path ? `${path}.${k}` : k));
  }
  if (Array.isArray(expected)) {
    const a: Json[] = Array.isArray(actual) ? actual : isEmpty(actual) ? [] : [actual as Json];
    const out: Mismatch[] = [];
    if (a.length !== expected.length && !(expected.length === 0 && a.length === 0)) {
      out.push({ path, expected, actual, reason: `expected ${expected.length} item(s), stored ${a.length}` });
    }
    for (let i = 0; i < Math.min(a.length, expected.length); i++) out.push(...compareDocuments(expected[i], a[i], `${path}[${i}]`));
    return out;
  }
  if (Array.isArray(actual) && actual.length === 1 && !isEmpty(expected)) return compareDocuments(expected, actual[0], path);
  if (leafEqual(expected, actual)) return [];
  return [{ path, expected, actual, reason: `expected ${show(expected)}, stored ${show(actual)}` }];
}
