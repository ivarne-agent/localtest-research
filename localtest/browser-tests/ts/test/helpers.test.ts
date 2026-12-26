// Pure helpers of the v9 driver and the app model (date and time entry, page order); invented values only.
import assert from 'node:assert/strict';
import { describe, it } from 'node:test';
import { pageOrder } from '../src/app.ts';
import { isoToDisplayDate, timeParts } from '../src/drivers/v9.ts';

describe('isoToDisplayDate', () => {
  it('defaults to DD.MM.YYYY', () => assert.equal(isoToDisplayDate('2024-03-07'), '07.03.2024'));
  it('honours DD/MM/YYYY', () => assert.equal(isoToDisplayDate('2024-03-07', 'DD/MM/YYYY'), '07/03/2024'));
  it('honours lower-case tokens', () => assert.equal(isoToDisplayDate('2024-03-07', 'dd.MM.yyyy'), '07.03.2024'));
  it('honours month first', () => assert.equal(isoToDisplayDate('2024-03-07T00:00:00Z', 'MM/DD/YYYY'), '03/07/2024'));
  it('leaves a non-date as is', () => assert.equal(isoToDisplayDate('i morgen', 'DD/MM/YYYY'), 'i morgen'));
});

describe('timeParts', () => {
  it('HH:mm', () => assert.deepEqual(timeParts('9:05'), ['09', '05']));
  it('HH:mm:ss', () => assert.deepEqual(timeParts('23:59:30'), ['23', '59', '30']));
  it('refuses other text', () => assert.throws(() => timeParts('kl 9')));
});

describe('pageOrder', () => {
  it('order wins', () => assert.deepEqual(pageOrder({ order: ['a', 'b'], groups: [{ order: ['c'] }] }), ['a', 'b']));
  it('groups one after the other', () => assert.deepEqual(pageOrder({ groups: [{ order: ['a'] }, { order: ['b', 'c'] }] }), ['a', 'b', 'c']));
  it('neither', () => assert.equal(pageOrder({}), undefined));
});

import { withoutPath } from '../src/document.ts';
describe('withoutPath', () => {
  it('drops a key', () => assert.deepEqual(withoutPath({ a: { b: [1], c: 2 } }, 'a.b'), { a: { c: 2 } }));
  it('inside a row', () => assert.deepEqual(withoutPath({ l: [{ x: 1, y: [2] }] }, 'l[0].y'), { l: [{ x: 1 }] }));
  it('a missing path leaves it', () => assert.deepEqual(withoutPath({ a: 1 }, 'b.c'), { a: 1 }));
});
