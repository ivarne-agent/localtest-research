import assert from 'node:assert/strict';
import { it } from 'node:test';
import { parseJsonc } from '../src/jsonc.ts';

it('comments, trailing commas and a byte order mark', () => {
  assert.deepEqual(parseJsonc('﻿{ "a": [1, 2,], // x\n "b": "//not a comment", /* c */ "c": { "d": 1, }, }'), { a: [1, 2], b: '//not a comment', c: { d: 1 } });
});
it('a comma before a commented-out item is not trailing', () => {
  assert.deepEqual(parseJsonc('[\n {"id": 1},\n // {\n //   "x": true\n // },\n {"id": 2}\n]'), [{ id: 1 }, { id: 2 }]);
});
it('a comma before a comment and the closing bracket is trailing', () => {
  assert.deepEqual(parseJsonc('[1,\n // two\n]'), [1]);
});
it('text with ",}" inside a string is kept', () => {
  assert.deepEqual(parseJsonc('{"a": ",}"}'), { a: ',}' });
});
