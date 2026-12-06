// Load for the PDP's process/authinfo lookup against Storage, in a running localtest-v2 stack.
//   k6 run -e SCENARIO=<decision|decision-with-task|authinfo|authinfo-no-token> [-e VUS=8 -e DURATION=30s] authinfo.k6.js
// decision:           POST authorization/api/v1/decision, write on a real instance in Task_1, no task in the request:
//                     the PDP reads the task from Storage's process/authinfo (what app-lib's AppAccessHandler causes).
// decision-with-task: the same with urn:altinn:task, so the PDP does not call Storage (control).
// authinfo:           GET storage .../process/authinfo with a valid platform access token (platform/authorization).
// authinfo-no-token:  the same without the token (401 where Storage requires it).
import http from 'k6/http';
import encoding from 'k6/encoding';
import { check } from 'k6';

const BASE = __ENV.BASE || 'http://local.altinn.cloud:8000';
const SCENARIO = __ENV.SCENARIO || 'decision';
const DIR = __ENV.TESTAPP_DIR || '../localtest/smoke/apps/ttd/testapp';
const metadata = open(`${DIR}/applicationmetadata.json`);
const policy = open(`${DIR}/policy.xml`).replace(/\[ORG\]|\[org\]/g, 'ttd').replace(/\[APP\]|\[app\]/g, 'testapp');

export const options = {
  scenarios: {
    load: { executor: 'constant-vus', vus: Number(__ENV.VUS || 8), duration: __ENV.DURATION || '30s', startTime: __ENV.WARMUP || '0s' },
    warmup: { executor: 'constant-vus', vus: Number(__ENV.VUS || 8), duration: __ENV.WARMUP || '0s', gracefulStop: '0s' },
  },
  summaryTrendStats: ['avg', 'min', 'med', 'p(90)', 'p(95)', 'p(99)', 'max', 'count'],
};
if (!__ENV.WARMUP) delete options.scenarios.warmup;

const S = 'http://www.w3.org/2001/XMLSchema#string';
const attr = (id, value) => ({ AttributeId: id, Value: String(value), DataType: S, IncludeInResult: false });
const text = (r) => String(r.body).replace(/"/g, '');

export function setup() {
  const studio = text(http.get(`${BASE}/Home/GetTestStudioToken`));
  const sophie = text(http.get(`${BASE}/Home/GetTestUserToken?userId=1337&authenticationLevel=2`));
  const org = text(http.get(`${BASE}/Home/GetTestOrgToken?org=ttd&orgNumber=991825827&authenticationLevel=3&scopes=altinn:serviceowner/instances.read%20altinn:serviceowner/instances.write`));
  const json = { 'Content-Type': 'application/json' };
  http.post(`${BASE}/authorization/api/v1/policies?org=ttd&app=testapp`, policy, { headers: { Authorization: `Bearer ${studio}`, 'Content-Type': 'application/xml' } });
  let md = http.post(`${BASE}/storage/api/v1/applications?appId=ttd/testapp`, metadata, { headers: { ...json, Authorization: `Bearer ${studio}` } });
  if (md.status !== 201) md = http.put(`${BASE}/storage/api/v1/applications/ttd/testapp`, metadata, { headers: { ...json, Authorization: `Bearer ${studio}` } });
  const inst = http.post(`${BASE}/storage/api/v1/instances?appId=ttd/testapp`, JSON.stringify({ instanceOwner: { partyId: '500000' }, appId: 'ttd/testapp', org: 'ttd' }), { headers: { ...json, Authorization: `Bearer ${sophie}` } });
  const id = inst.json('id');
  const ps = http.put(`${BASE}/storage/api/v1/instances/${id}/process`, JSON.stringify({ started: '2026-10-17T07:00:00Z', startEvent: 'StartEvent_1', currentTask: { flow: 2, elementId: 'Task_1', name: 'Utfylling', altinnTaskType: 'data', started: '2026-10-17T07:00:00Z' } }), { headers: { ...json, Authorization: `Bearer ${org}` } });
  if (!id || ps.status !== 200) throw new Error(`setup failed: metadata ${md.status}, instance ${inst.status}, process ${ps.status}`);
  const pat = String(http.get(`${BASE}/mockporten/api/GetPlatformAccessToken?env=localtest&app=authorization`, { auth: 'basic', headers: { Authorization: `Basic ${encoding.b64encode('localtest:localtest')}` } }).body);

  // The request the app's PEP builds (Altinn.Common.PEP), as components/authorization/smoke-test.sh does.
  const claims = JSON.parse(encoding.b64decode(sophie.split('.')[1], 'rawurl', 's'));
  const subject = Object.entries(claims).filter(([k]) => k.startsWith('urn:') && k !== 'urn:altinn:userid' && k !== 'urn:altinn:partyid').map(([k, v]) => attr(k, v));
  subject.push(attr('urn:altinn:userid', claims['urn:altinn:userid']));
  const resource = [attr('urn:altinn:org', 'ttd'), attr('urn:altinn:app', 'testapp'), attr('urn:altinn:partyid', '500000'), attr('urn:altinn:instance-id', id)];
  const decision = (res) => JSON.stringify({ Request: { AccessSubject: [{ Attribute: subject }], Action: [{ Attribute: [{ ...attr('urn:oasis:names:tc:xacml:1.0:action:action-id', 'write'), IncludeInResult: true }] }], Resource: [{ Attribute: res }] } });
  return { id, pat, withoutTask: decision(resource), withTask: decision([...resource, attr('urn:altinn:task', 'Task_1')]) };
}

export default function (d) {
  if (SCENARIO === 'decision' || SCENARIO === 'decision-with-task') {
    const r = http.post(`${BASE}/authorization/api/v1/decision`, SCENARIO === 'decision' ? d.withoutTask : d.withTask, { headers: { 'Content-Type': 'application/json' }, tags: { name: SCENARIO } });
    check(r, { 'Permit': (x) => x.status === 200 && x.json('response.0.decision') === 'Permit' });
  } else {
    const headers = SCENARIO === 'authinfo' ? { PlatformAccessToken: d.pat } : {};
    const r = http.get(`${BASE}/storage/api/v1/instances/${d.id}/process/authinfo`, { headers, tags: { name: SCENARIO } });
    check(r, { 'expected status': (x) => x.status === Number(__ENV.EXPECT || 200) });
  }
}
