// Turning a supplied document into an ordered list of fills (../../spec/semantics.md, "Driving the form").
import { leaves, type Json } from './document.ts';
import { resolveField, type Candidate, type LayoutSet } from './layout.ts';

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
  for (const leaf of leaves(doc)) {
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
  return { ops, unfillable };
}
