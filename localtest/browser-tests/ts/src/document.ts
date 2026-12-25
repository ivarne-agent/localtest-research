// Form documents: merging the partial documents steps supply, and walking them as data model paths.
// The rules are in ../../spec/semantics.md ("Documents"); the fixtures in ../../spec/fixtures test them.

export type Json = null | boolean | number | string | Json[] | { [key: string]: Json };
export type JsonObject = { [key: string]: Json };

export function isObject(v: unknown): v is JsonObject {
  return typeof v === 'object' && v !== null && !Array.isArray(v);
}

/** Merge `patch` onto `base`: objects key by key, lists index by index, anything else replaced (null too). */
export function mergeDocuments(base: Json | undefined, patch: Json): Json {
  if (isObject(patch)) {
    const out: JsonObject = isObject(base) ? { ...base } : {};
    for (const [k, v] of Object.entries(patch)) out[k] = mergeDocuments(out[k], v);
    return out;
  }
  if (Array.isArray(patch)) {
    const b = Array.isArray(base) ? base : [];
    const out: Json[] = [];
    const n = Math.max(b.length, patch.length);
    for (let i = 0; i < n; i++) out.push(i < patch.length ? mergeDocuments(b[i], patch[i]) : b[i]);
    return out;
  }
  return patch;
}

export interface Leaf {
  /** The path with list indices, as in the spec: `a.b[0].c`. */
  path: string;
  /** The path without indices, as layouts bind it: `a.b.c`. */
  field: string;
  /** The list indices on the way, outermost first. */
  indices: number[];
  value: Json;
}

function isPrimitiveList(v: Json[]): boolean {
  return v.every((x) => x === null || typeof x !== 'object');
}

/**
 * The leaves of a document in document order. A leaf is a primitive, null, an empty object, or a list whose items are
 * all primitives (one value for a multi-value component). A list of objects is a repeating group: its items are walked
 * with the index in the path.
 */
export function leaves(doc: Json, prefix = '', field = '', indices: number[] = []): Leaf[] {
  if (isObject(doc)) {
    const entries = Object.entries(doc);
    if (entries.length === 0 && prefix) return [{ path: prefix, field, indices, value: doc }];
    return entries.flatMap(([k, v]) =>
      leaves(v, prefix ? `${prefix}.${k}` : k, field ? `${field}.${k}` : k, indices),
    );
  }
  if (Array.isArray(doc) && !isPrimitiveList(doc)) {
    return doc.flatMap((item, i) => leaves(item, `${prefix}[${i}]`, field, [...indices, i]));
  }
  return [{ path: prefix, field, indices, value: doc }];
}

/** `a.b[0].c` → `a.b.c`. */
export function stripIndices(path: string): string {
  return path.replace(/\[\d+\]/g, '');
}

export interface PathSegment {
  key: string;
  index?: number;
}

/** `a.b[0].c` → [{key:a},{key:b,index:0},{key:c}]. */
export function parsePath(path: string): PathSegment[] {
  const out: PathSegment[] = [];
  for (const part of path.split('.')) {
    const m = /^([^[\]]+)((?:\[\d+\])*)$/.exec(part);
    if (!m) throw new Error(`invalid data model path: ${path}`);
    const idx = [...m[2].matchAll(/\[(\d+)\]/g)].map((x) => Number(x[1]));
    if (idx.length === 0) out.push({ key: m[1] });
    else {
      out.push({ key: m[1], index: idx[0] });
      for (const i of idx.slice(1)) out.push({ key: '', index: i });
    }
  }
  return out;
}

/** The value at a path, undefined when missing. */
export function getPath(doc: Json | undefined, path: string): Json | undefined {
  let cur: Json | undefined = doc;
  for (const seg of parsePath(path)) {
    if (seg.key) {
      if (!isObject(cur)) return undefined;
      cur = cur[seg.key];
    }
    if (seg.index !== undefined) {
      if (!Array.isArray(cur)) return seg.index === 0 && cur !== undefined && cur !== null ? cur : undefined;
      cur = cur[seg.index];
    }
  }
  return cur;
}
