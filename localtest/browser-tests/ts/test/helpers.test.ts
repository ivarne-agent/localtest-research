// Pure helpers of the v9 driver and the app model (date and time entry, page order); invented values only.
import assert from 'node:assert/strict';
import { describe, it } from 'node:test';
import { pageOrder } from '../src/app.ts';
import { isoToDisplayDate, timeParts, urlOnInstance, urlOnTask } from '../src/drivers/v9.ts';

describe('isoToDisplayDate', () => {
  it('defaults to DD.MM.YYYY', () => assert.equal(isoToDisplayDate('2024-03-07'), '07.03.2024'));
  it('honours DD/MM/YYYY', () => assert.equal(isoToDisplayDate('2024-03-07', 'DD/MM/YYYY'), '07/03/2024'));
  it('honours lower-case tokens', () => assert.equal(isoToDisplayDate('2024-03-07', 'dd.MM.yyyy'), '07.03.2024'));
  it('honours month first', () => assert.equal(isoToDisplayDate('2024-03-07T00:00:00Z', 'MM/DD/YYYY'), '03/07/2024'));
  it('leaves a non-date as is', () => assert.equal(isoToDisplayDate('i morgen', 'DD/MM/YYYY'), 'i morgen'));
});

describe('urlOnInstance, urlOnTask', () => {
  const id = '501337/11111111-2222-3333-4444-555555555555';
  const app = 'http://local.altinn.cloud:8000/ttd/app';
  it('the instance without a task (the provider\'s return URL)', () => {
    assert.ok(urlOnInstance(`${app}/instance/${id}`, id));
    assert.ok(!urlOnTask(`${app}/instance/${id}`, id, 'Task_2'));
  });
  it('a page of the task, with a query', () => assert.ok(urlOnTask(`${app}/instance/${id}/Task_2/page1?lang=nb`, id, 'Task_2')));
  it('v8: in the hash', () => assert.ok(urlOnTask(`${app}/#/instance/${id}/Task_2`, id, 'Task_2')));
  it('not another task with the same prefix', () => assert.ok(!urlOnTask(`${app}/instance/${id}/Task_20`, id, 'Task_2')));
  it('not another instance of the party', () => assert.ok(!urlOnInstance(`${app}/instance/${id}0`, id)));
  it('not the payment provider', () => assert.ok(!urlOnInstance('http://local.altinn.cloud:8000/localtest/api/nets/hostedpaymentpage/?pid=x', id)));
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
