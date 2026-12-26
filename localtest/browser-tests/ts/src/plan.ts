// Turning a supplied document into an ordered list of fills (../../spec/semantics.md, "Driving the form").
import { isObject, leaves, rowDeletions, withoutDeletions, type Json, type RowDeletion } from './document.ts';
import { resolveField, resolveGroup, type Candidate, type LayoutSet } from './layout.ts';

export interface FillOp {
  path: string;
  field: string;
  value: Json;
  /** Row index per repeating group level, outermost first. */
  rows: number[];
  /** Fillable components bound to the field with the same group depth, in the order to try them. */
  candidates: Candidate[];
}

export interface Unfillable {
  path: string;
  reason: string;
}

export interface FillPlan {
  ops: FillOp[];
  unfillable: Unfillable[];
  /** Rows to delete after the fills, in the order to delete them (see rowDeletions). */
  deletions: RowDeletion[];
}

/** A list holds rows when an item is an object or a repeating group is bound to it; else it is one multi-value field. */
export function rowListTest(set: LayoutSet, dataType: string) {
  return (field: string, items: Json[] | null) => (items ?? []).some(isObject) || resolveGroup(set, dataType, field).length > 0;
}

function cmp(a: number[], b: number[]): number {
  for (let i = 0; i < Math.max(a.length, b.length); i++) {
    const d = (a[i] ?? -1) - (b[i] ?? -1);
    if (d) return d;
  }
  return 0;
}

/**
 * The fills for one document: every leaf with at least one fillable component bound to it, ordered by page, then the
 * top-level component that holds it, then row, then layout order. Leaves without one are reported, not filled.
 */
export function planFill(set: LayoutSet, dataType: string, doc: Json): FillPlan {
  const ops: FillOp[] = [];
  const unfillable: Unfillable[] = [];
  const isRowList = rowListTest(set, dataType);
  const deletions = rowDeletions(doc, isRowList);
  for (const leaf of leaves(withoutDeletions(doc, isRowList) ?? {})) {
    // {} in a list of rows is the placeholder for a row left as it is.
    if (isObject(leaf.value) && Object.keys(leaf.value).length === 0 && leaf.path.endsWith(']')) continue;
    const all = resolveField(set, dataType, leaf.field);
    const sameDepth = all.filter((c) => c.groups.length === leaf.indices.length);
    const candidates = sameDepth.filter((c) => c.fillable);
    if (candidates.length === 0) {
      const why = all.length === 0
        ? 'no component is bound to it'
        : sameDepth.length === 0
          ? 'its list depth does not match a repeating group'
          : sameDepth.map((c) => `${c.componentId}: ${c.reason}`).join('; ');
      unfillable.push({ path: leaf.path, reason: why });
      continue;
    }
    ops.push({ path: leaf.path, field: leaf.field, value: leaf.value, rows: leaf.indices, candidates });
  }
  ops.sort((a, b) => {
    const ca = a.candidates[0], cb = b.candidates[0];
    return (
      ca.pageIndex - cb.pageIndex ||
      ca.topIndex - cb.topIndex ||
      cmp(a.rows, b.rows) ||
      ca.componentIndex - cb.componentIndex
    );
  });
  return { ops, unfillable, deletions };
}
