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
const DATE_TIME_MIDNIGHT = /^(\d{4}-\d{2}-\d{2})T00:00(:00(\.0+)?)?(Z|[+-]\d{2}:?\d{2})?$/;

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
  return subset(expected, actual, path);
}

/**
 * Exhaustive comparison: the subset comparison, and also every non-empty leaf of `actual` (and every list row) must be
 * in `expected`. Empty stored values (null, "", empty list, empty object) absent from `expected` are not differences.
 */
export function compareDocumentsExact(expected: Json | undefined, actual: Json | undefined): Mismatch[] {
  return [...subset(expected, actual, ''), ...extras(expected, actual, '')];
}

/**
 * The value of key `k` in `o`: the exact key, else the one key equal to it without case (an app's JSON can name a
 * property differently from the model schema, as Seres attributes `versjon` for the schema's `Versjon`).
 */
export function keyOf(o: { [key: string]: Json }, k: string): string | undefined {
  if (k in o) return k;
  const lower = k.toLowerCase();
  const found = Object.keys(o).filter((x) => x.toLowerCase() === lower);
  return found.length === 1 ? found[0] : undefined;
}

function join(path: string, k: string): string {
  return path ? `${path}.${k}` : k;
}

/** The non-empty leaves of a stored subtree nothing in the expected document covers. */
function unexpectedLeaves(actual: Json | undefined, path: string): Mismatch[] {
  if (isObject(actual)) return Object.entries(actual).flatMap(([k, v]) => unexpectedLeaves(v, join(path, k)));
  if (Array.isArray(actual)) {
    if (actual.length > 0 && actual.every((x) => !isObject(x) && !Array.isArray(x))) {
      return [{ path, expected: undefined, actual, reason: `unexpected ${path}: stored ${show(actual)}` }];
    }
    return actual.flatMap((v, i) => unexpectedLeaves(v, `${path}[${i}]`));
  }
  if (isEmpty(actual)) return [];
  return [{ path, expected: undefined, actual, reason: `unexpected ${path}: stored ${show(actual)}` }];
}

/** What `actual` holds beyond `expected`; differences at paths `expected` gives are the subset comparison's. */
function extras(expected: Json | undefined, actual: Json | undefined, path: string): Mismatch[] {
  if (expected === undefined) return unexpectedLeaves(actual, path);
  if (isObject(actual)) {
    if (Array.isArray(expected) && expected.length === 1) return extras(expected[0], actual, path);
    if (!isObject(expected)) return [];
    return Object.entries(actual).flatMap(([k, v]) => {
      const ek = keyOf(expected, k);
      return extras(ek === undefined ? undefined : expected[ek], v, join(path, k));
    });
  }
  if (Array.isArray(actual)) {
    if (!Array.isArray(expected)) return actual.length === 1 ? extras(expected, actual[0], `${path}[0]`) : [];
    // Rows beyond the expected ones are already a length difference in the subset comparison.
    const out: Mismatch[] = [];
    for (let i = 0; i < Math.min(actual.length, expected.length); i++) out.push(...extras(expected[i], actual[i], `${path}[${i}]`));
    return out;
  }
  return [];
}

function subset(expected: Json | undefined, actual: Json | undefined, path: string): Mismatch[] {
  if (isObject(expected)) {
    if (Array.isArray(actual) && actual.length === 1) return subset(expected, actual[0], path);
    if (actual !== undefined && actual !== null && !isObject(actual)) {
      return [{ path, expected, actual, reason: `expected an object, stored ${show(actual)}` }];
    }
    const a = isObject(actual) ? actual : {};
    return Object.entries(expected).flatMap(([k, v]) => {
      const ak = keyOf(a, k);
      return subset(v, ak === undefined ? undefined : a[ak], path ? `${path}.${k}` : k);
    });
  }
  if (Array.isArray(expected)) {
    const a: Json[] = Array.isArray(actual) ? actual : isEmpty(actual) ? [] : [actual as Json];
    const out: Mismatch[] = [];
    if (a.length !== expected.length && !(expected.length === 0 && a.length === 0)) {
      out.push({ path, expected, actual, reason: `expected ${expected.length} item(s), stored ${a.length}` });
    }
    for (let i = 0; i < Math.min(a.length, expected.length); i++) out.push(...subset(expected[i], a[i], `${path}[${i}]`));
    return out;
  }
  if (Array.isArray(actual) && actual.length === 1 && !isEmpty(expected)) return subset(expected, actual[0], path);
  if (leafEqual(expected, actual)) return [];
  return [{ path, expected, actual, reason: `expected ${show(expected)}, stored ${show(actual)}` }];
}
