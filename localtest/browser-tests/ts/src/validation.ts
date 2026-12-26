// Pure parts of the validation check (../../spec/semantics.md, "Validation").
import { stripIndices } from './document.ts';

/**
 * Whether an error at `path` of `dataType` is at a path the expectation lists (`listed`: `dataType:path` keys). The
 * error report names a field inside a closed repeating-group row by the component's id without the row, which gives
 * the path without indices (`rows.amount`); it then matches every listed path of that field in any row
 * (`rows[2].amount`). A path with indices matches only itself.
 */
export function errorPathListed(listed: Iterable<string>, dataType: string | undefined, path: string, rowless: boolean): boolean {
  for (const key of listed) {
    const i = key.indexOf(':');
    const dt = key.slice(0, i), p = key.slice(i + 1);
    if ((dataType ?? '') !== dt) continue;
    if (p === path) return true;
    if (rowless && !/\[\d+\]/.test(path) && stripIndices(p) === path) return true;
  }
  return false;
}
