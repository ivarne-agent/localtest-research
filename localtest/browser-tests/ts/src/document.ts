// Form documents: merging the partial documents steps supply, and walking them as data model paths.
// The rules are in ../../spec/semantics.md ("Documents"); the fixtures in ../../spec/fixtures test them.

export type Json = null | boolean | number | string | Json[] | { [key: string]: Json };
export type JsonObject = { [key: string]: Json };

export function isObject(v: unknown): v is JsonObject {
  return typeof v === 'object' && v !== null && !Array.isArray(v);
}

/**
 * Merge `patch` onto `base`: objects key by key (a missing key keeps the base's value), lists index by index, anything
 * else replaced (null too: an explicit null clears a field, or deletes every row of a list). A `null` item in a list
 * deletes that row; the patch's indices are the rows' positions before the patch, so `[null, {...}, null]` deletes rows
 * 0 and 2 and changes row 1, which ends at index 0. `{}` leaves a row as it is.
 */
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
    for (let i = 0; i < n; i++) {
      if (i < patch.length && patch[i] === null) continue;
      out.push(i < patch.length ? mergeDocuments(b[i], patch[i]) : b[i]);
    }
    return out;
  }
  return patch;
}

export interface RowDeletion {
  /** The list's field without indices (the repeating group's binding). */
  field: string;
  /** The list's path with the outer rows' indices, as before the patch. */
  path: string;
  /** Row indices of the enclosing lists, outermost first, as before the patch. */
  outer: number[];
  /** The row to delete, as before the patch; undefined: every row. */
  row?: number;
}

/**
 * The row deletions a patch asks for: a null item of a list of rows, and null for a whole list of rows. `isRowList`
 * says whether the list at a field holds rows (a repeating group) rather than values (a multi-value component); a null
 * item in a list of values is an error. Returned in the order to perform them: rows inside a deleted row dropped, the
 * rest highest index first (index vectors compared outermost first), so a deletion never moves a row still to delete.
 */
export function rowDeletions(patch: Json, isRowList: (field: string, items: Json[] | null) => boolean): RowDeletion[] {
  const out: RowDeletion[] = [];
  const walk = (v: Json, path: string, field: string, outer: number[]) => {
    if (isObject(v)) {
      for (const [k, x] of Object.entries(v)) {
        const p = path ? `${path}.${k}` : k, f = field ? `${field}.${k}` : k;
        if (x === null && isRowList(f, null)) out.push({ field: f, path: p, outer });
        else walk(x, p, f, outer);
      }
      return;
    }
    if (!Array.isArray(v)) return;
    const rows = isRowList(field, v);
    v.forEach((item, i) => {
      if (item === null) {
        if (!rows) throw new Error(`${path}[${i}]: null in a list of values; give null (or []) for ${path} to clear it`);
        out.push({ field, path, outer, row: i });
      } else if (rows) walk(item, `${path}[${i}]`, field, [...outer, i]);
    });
  };
  walk(patch, '', '', []);
  const vec = (d: RowDeletion) => [...d.outer, d.row ?? -1];
  const inside = (d: RowDeletion, e: RowDeletion) =>
    e !== d && e.row !== undefined && d.path.startsWith(`${e.path}[${e.row}]`) && d.outer.length > e.outer.length;
  const insideAll = (d: RowDeletion, e: RowDeletion) => e !== d && e.row === undefined && d.path.startsWith(`${e.path}[`);
  return out
    .filter((d) => !out.some((e) => inside(d, e) || insideAll(d, e)))
    .sort((a, b) => {
      const x = vec(a), y = vec(b);
      for (let i = 0; i < Math.max(x.length, y.length); i++) {
        const d = (y[i] ?? Infinity) - (x[i] ?? Infinity);
        if (d) return d;
      }
      return a.path < b.path ? 1 : a.path > b.path ? -1 : 0;
    });
}

/** The patch without its row deletions: a deleted row becomes `{}` (left alone), a deleted list is dropped. */
export function withoutDeletions(patch: Json, isRowList: (field: string, items: Json[] | null) => boolean, field = ''): Json | undefined {
  if (isObject(patch)) {
    const out: JsonObject = {};
    for (const [k, x] of Object.entries(patch)) {
      const f = field ? `${field}.${k}` : k;
      if (x === null && isRowList(f, null)) continue;
      out[k] = withoutDeletions(x, isRowList, f) as Json;
    }
    return out;
  }
  if (Array.isArray(patch) && isRowList(field, patch)) return patch.map((x) => (x === null ? {} : (withoutDeletions(x, isRowList, field) as Json)));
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

/** A copy of `doc` without the value at `path` (a key of an object, reached through objects and list rows). */
export function withoutPath(doc: Json | undefined, path: string): Json | undefined {
  const segs = parsePath(path);
  const walk = (cur: Json | undefined, i: number): Json | undefined => {
    if (i >= segs.length) return undefined;
    const seg = segs[i];
    let v: Json | undefined = cur;
    if (seg.key) {
      if (!isObject(cur)) return cur;
      if (seg.index === undefined && i === segs.length - 1) {
        const { [seg.key]: _gone, ...rest } = cur;
        return rest;
      }
      if (!(seg.key in cur)) return cur;
      v = cur[seg.key];
      if (seg.index === undefined) return { ...cur, [seg.key]: walk(v, i + 1) as Json };
    }
    if (seg.index !== undefined) {
      if (!Array.isArray(v)) return cur;
      const list = [...v];
      list[seg.index] = walk(list[seg.index], i + 1) as Json;
      return seg.key && isObject(cur) ? { ...cur, [seg.key]: list } : list;
    }
    return cur;
  };
  return walk(doc, 0);
}
