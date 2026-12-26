// The per-app test schema (../../spec/semantics.md, "The per-app schema"): the base test schema with `data`,
// `expect.stored`, `expect.validation` and `expect.attachments` narrowed to the app's data types and model schemas.
// Self-contained (no reference to the base file), deterministic, standard JSON Schema 2020-12.
import { existsSync, readdirSync, readFileSync } from 'node:fs';
import path from 'node:path';
import { appFolder, isFormDataType, type AppMetadata } from './app.ts';
import { parseJsonc } from './jsonc.ts';

type Schema = Record<string, unknown>;

export const APP_SCHEMA_FILE = 'app-tests.schema.json';

/** Keywords kept in a model schema's partial copy; everything else (constraints, Altinn's @xsd keywords) is dropped. */
const KEEP = new Set(['type', 'properties', 'items', 'additionalProperties', '$ref', 'allOf', 'anyOf', 'oneOf', 'description', 'title', 'prefixItems']);
const CONTAINERS = new Set(['$defs', 'definitions']);

/**
 * A deep-partial, structural copy of a model schema: no `required`, no value constraints, every typed leaf also allows
 * null (a supplied null clears a field), objects with `properties` closed so a misspelt field is an error, and every
 * internal `$ref` rebased to where the copy lives in the generated document.
 */
export function partialModelSchema(model: Schema, base: string): Schema {
  const rebase = (ref: string): string => {
    if (ref === '#') return base;
    if (ref.startsWith('#/')) return `${base}/${ref.slice(2)}`;
    return ref;
  };
  // An object that is a branch of an allOf (directly, or a definition an allOf branch refers to) must stay open: each
  // branch sees only its own properties, so closing it would refuse the other branches' fields. The node holding the
  // allOf is closed instead with unevaluatedProperties, which sees the properties of every branch.
  const allOfRefs = new Set<string>();
  const scan = (s: unknown): void => {
    if (Array.isArray(s)) return s.forEach(scan);
    if (!s || typeof s !== 'object') return;
    const src = s as Schema;
    if (Array.isArray(src.allOf)) for (const b of src.allOf as Schema[]) if (typeof b?.$ref === 'string') allOfRefs.add(b.$ref);
    Object.values(src).forEach(scan);
  };
  scan(model);
  const walk = (s: unknown, pointer: string, open: boolean): unknown => {
    if (Array.isArray(s)) return s.map((x, i) => walk(x, `${pointer}/${i}`, open));
    if (!s || typeof s !== 'object') return s;
    const src = s as Schema;
    const out: Schema = {};
    for (const k of Object.keys(src).sort()) {
      const v = src[k];
      const at = `${pointer}/${k}`;
      if (k === '$ref' && typeof v === 'string') out[k] = rebase(v);
      else if (k === 'properties' || CONTAINERS.has(k)) {
        const o: Schema = {};
        for (const pk of Object.keys(v as Schema).sort()) {
          const child = `${at}/${pk.replace(/~/g, '~0').replace(/\//g, '~1')}`;
          o[pk] = walk((v as Schema)[pk], child, CONTAINERS.has(k) && allOfRefs.has(child));
        }
        out[k] = o;
      } else if (k === 'type') {
        const types = Array.isArray(v) ? [...v] : [v];
        if (!types.includes('null')) types.push('null');
        out[k] = types.length === 1 ? types[0] : types.sort();
      } else if (k === 'allOf') out[k] = (v as unknown[]).map((x, i) => walk(x, `${at}/${i}`, true));
      else if (k === 'items' && v && typeof v === 'object' && !Array.isArray(v)) {
        // A null item deletes a row of a list of rows; in a list of values (a multi-value field) it is refused.
        const items = walk(v, at, false) as Schema;
        const types = Array.isArray(items.type) ? (items.type as string[]) : items.type ? [items.type as string] : [];
        if (types.length && !types.includes('object')) {
          const rest = types.filter((x) => x !== 'null');
          items.type = rest.length === 1 ? rest[0] : rest;
        }
        out[k] = items;
      }
      else if (KEEP.has(k)) out[k] = walk(v, at, false);
    }
    const closable = src.additionalProperties === undefined && src.patternProperties === undefined && src.unevaluatedProperties === undefined;
    if (!open && closable) {
      if (out.allOf) out.unevaluatedProperties = false;
      else if (out.properties) out.additionalProperties = false;
    }
    return out;
  };
  return walk(model, '#', false) as Schema;
}

function resolveRef(root: Schema, ref: string, base: string): Schema | undefined {
  if (!ref.startsWith(`${base}/`) && ref !== base) return undefined;
  let cur: unknown = root;
  for (const seg of ref.slice(2).split('/')) cur = (cur as Schema | undefined)?.[seg.replace(/~1/g, '/').replace(/~0/g, '~')];
  return cur as Schema | undefined;
}

/**
 * Every path of a (partial) model schema, `[]` marking a list index: `root.list[].field`. A `$ref` already being
 * walked on the way here (a recursive model) is not followed again; the data depth is capped at 40 properties.
 */
export function modelPaths(doc: Schema, start: Schema, base: string): string[] {
  const out = new Set<string>();
  const walk = (s: Schema | undefined, prefix: string, depth: number, refs: string[] = []) => {
    if (!s || depth > 40) return;
    if (typeof s.$ref === 'string') {
      if (refs.includes(s.$ref)) return;
      return walk(resolveRef(doc, s.$ref, base), prefix, depth, [...refs, s.$ref]);
    }
    for (const k of ['allOf', 'anyOf', 'oneOf']) for (const x of (s[k] as Schema[] | undefined) ?? []) walk(x, prefix, depth, refs);
    const props = s.properties as Record<string, Schema> | undefined;
    // Every node is a path validation can be reported at: leaves, and objects and lists themselves (a backend
    // validator may report at a repeating group's list, a min/max count for example).
    if (prefix && (props || s.items)) out.add(prefix);
    if (props) {
      for (const [k, v] of Object.entries(props)) walk(v, prefix ? `${prefix}.${k}` : k, depth + 1, refs);
      return;
    }
    if (s.items && typeof s.items === 'object') {
      const before = out.size;
      walk(s.items as Schema, `${prefix}[]`, depth + 1, refs);
      if (out.size > before) return;
    }
    if (prefix && !s.allOf && !s.anyOf && !s.oneOf) out.add(prefix);
  };
  walk(start, '', 0);
  return [...out].sort();
}

function escapeRegex(s: string): string {
  return s.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
}

/** Find the model schema of a form data type: models/<last segment of classRef>.schema.json, else <dataTypeId>.schema.json. */
export function modelSchemaFile(appDir: string, classRef: string, dataTypeId: string): string | undefined {
  const dir = path.join(appDir, 'models');
  if (!existsSync(dir)) return undefined;
  const files = readdirSync(dir).filter((f) => f.endsWith('.schema.json'));
  const last = classRef.split('.').pop() ?? '';
  for (const name of [last, dataTypeId]) {
    const f = files.find((x) => x.toLowerCase() === `${name.toLowerCase()}.schema.json`);
    if (f) return path.join(dir, f);
  }
  return undefined;
}

export interface AppSchemaResult {
  schema: Schema;
  text: string;
  notes: string[];
}

const FILE_PATH = { type: 'string', pattern: '\\.(xml|json)$', description: 'A path (relative to the test file\'s folder) to an XML or JSON document.' };

export function generateAppSchema(baseSchema: Schema, appDir: string): AppSchemaResult {
  const app = appFolder(appDir);
  const meta = parseJsonc(readFileSync(path.join(app, 'config', 'applicationmetadata.json'), 'utf8')) as AppMetadata;
  const notes: string[] = [];
  const s = JSON.parse(JSON.stringify(baseSchema)) as Schema;
  const defs = s.$defs as Record<string, Schema>;
  delete s.$id;
  s.title = `Browser tests for ${meta.id}`;
  s.$comment = `Generated from ${meta.id}'s config/applicationmetadata.json and models/*.schema.json by the browser-test runner (every run, and the schema command). Do not edit; commit it beside the tests.`;
  (s.properties as Record<string, Schema>).app = { const: meta.id, description: 'The app as org/app; this schema is for this app only.' };

  const dataProps: Record<string, Schema> = {};
  const storedProps: Record<string, Schema> = {};
  const validationProps: Record<string, Schema> = {};
  const attachmentProps: Record<string, Schema> = {};
  for (const dt of [...meta.dataTypes].sort((a, b) => a.id.localeCompare(b.id))) {
    if (dt.id === 'ref-data-as-pdf' || (dt.maxCount === 0 && !isFormDataType(dt))) continue;
    if (isFormDataType(dt)) {
      const key = `model:${dt.id}`;
      const file = modelSchemaFile(app, dt.appLogic!.classRef!, dt.id);
      let model: Schema = { type: 'object', description: `No model schema found for ${dt.id}; any object is accepted.` };
      if (file) {
        const pointer = `#/$defs/${key.replace(/~/g, '~0').replace(/\//g, '~1')}`;
        model = partialModelSchema(parseJsonc(readFileSync(file, 'utf8')) as Schema, pointer);
        model.description = `${dt.id}: a partial document of the data model ${path.basename(file)} (merged over earlier steps).`;
        defs[key] = model;
        const paths = modelPaths(s, model, pointer);
        const plain = paths.filter((p) => !p.includes('[]'));
        const indexed = paths.filter((p) => p.includes('[]'));
        const anyOf: Schema[] = [];
        if (plain.length) anyOf.push({ enum: plain });
        if (indexed.length) anyOf.push({ pattern: `^(${indexed.map((p) => escapeRegex(p).replace(/\\\[\\\]/g, '\\[\\d+\\]')).join('|')})$` });
        validationProps[dt.id] = {
          type: 'object',
          description: `${dt.id}: data model path → expected message(s).`,
          propertyNames: anyOf.length ? { anyOf } : {},
          additionalProperties: { $ref: '#/$defs/messages' },
        };
      } else {
        notes.push(`${dt.id}: no model schema in ${path.join(app, 'models')}; its documents are not checked`);
        defs[key] = model;
        validationProps[dt.id] = { type: 'object', additionalProperties: { $ref: '#/$defs/messages' } };
      }
      const ref = { $ref: `#/$defs/${key}` };
      dataProps[dt.id] = { oneOf: [ref, FILE_PATH], description: `Form data type ${dt.id}: a partial document or a path to an XML or JSON file.` };
      storedProps[dt.id] = { oneOf: [ref, FILE_PATH], description: `The stored ${dt.id} document expected.` };
    } else {
      const files = { type: 'array', items: { $ref: '#/$defs/fileItem' }, description: `Attachment data type ${dt.id}: files to upload (a path, or {file, tag}).` };
      dataProps[dt.id] = files;
      attachmentProps[dt.id] = { type: 'array', items: { type: 'string' }, description: `File names stored as ${dt.id}.` };
      validationProps[dt.id] = { $ref: '#/$defs/messages', description: `Attachment data type ${dt.id}: the message(s) expected at its upload component.` };
    }
  }
  defs.dataMap = { type: 'object', description: 'Keyed by the app\'s dataTypeIds.', properties: dataProps, additionalProperties: false };
  defs.storedMap = { type: 'object', description: 'Keyed by the app\'s form dataTypeIds.', properties: storedProps, additionalProperties: false };
  validationProps.$task = (defs.validation as Schema).properties
    ? ((defs.validation as Schema).properties as Record<string, Schema>).$task
    : { $ref: '#/$defs/messages' };
  defs.validation = { type: 'object', description: 'Keyed by dataTypeId: for a form data type data model path → message(s), for an attachment data type the message(s) at its upload component. {} means no errors.', properties: validationProps, additionalProperties: false };
  defs.attachmentsMap = { type: 'object', description: 'Keyed by attachment dataTypeId.', properties: attachmentProps, additionalProperties: false };

  const sorted = sortKeys(s) as Schema;
  return { schema: sorted, text: `${JSON.stringify(sorted, null, 2)}\n`, notes };
}

/** Keys sorted at every level, except inside `properties`-like maps where order is meaningful to readers only. */
function sortKeys(v: unknown): unknown {
  if (Array.isArray(v)) return v.map(sortKeys);
  if (!v || typeof v !== 'object') return v;
  const out: Record<string, unknown> = {};
  for (const k of Object.keys(v as object).sort()) out[k] = sortKeys((v as Record<string, unknown>)[k]);
  return out;
}
