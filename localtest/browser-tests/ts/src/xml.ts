// XML documents in the JSON shape of the data model (../../spec/semantics.md, "XML documents").
import { XMLParser } from 'fast-xml-parser';
import type { Json, JsonObject } from './document.ts';

const parser = new XMLParser({
  ignoreAttributes: false,
  attributeNamePrefix: '@',
  removeNSPrefix: true,
  parseTagValue: false,
  parseAttributeValue: false,
  trimValues: true,
  ignoreDeclaration: true,
  ignorePiTags: true,
});

function convert(node: unknown): Json {
  if (Array.isArray(node)) return node.map(convert);
  if (node === null || node === undefined || node === '') return null;
  if (typeof node !== 'object') return String(node);
  const obj = node as Record<string, unknown>;
  if (obj['@nil'] === 'true') return null;
  const children = Object.entries(obj).filter(([k]) => !k.startsWith('@') && k !== '#text');
  if (children.length === 0) {
    const text = obj['#text'];
    return text === undefined || text === '' ? null : String(text);
  }
  const out: JsonObject = {};
  for (const [k, v] of children) out[k] = convert(v);
  return out;
}

/** The document element's content as JSON: child elements become keys, repeated siblings lists, text stays text. */
export function xmlToJson(xml: string): { root: string; value: Json } {
  const parsed = parser.parse(xml) as Record<string, unknown>;
  const roots = Object.keys(parsed).filter((k) => !k.startsWith('?') && !k.startsWith('#'));
  if (roots.length !== 1) throw new Error(`expected one document element, found ${roots.length}`);
  const value = convert(parsed[roots[0]]);
  return { root: roots[0], value: value === null ? {} : value };
}
