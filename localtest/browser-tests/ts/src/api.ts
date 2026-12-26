// The app's and the stack's HTTP API, as the signed-in user (bearer token, no cookies: with the session cookie the app
// demands an XSRF token on writes). Used to create instances and to read what was stored; the form itself is driven
// in the browser.

export interface Instance {
  id: string;
  instanceOwner: { partyId: string };
  process?: { currentTask?: { elementId: string } | null; ended?: string | null } | null;
  data: { id: string; dataType: string; filename?: string | null; contentType?: string; tags?: string[] | null }[];
}

export interface ValidationIssue {
  severity: number;
  field?: string | null;
  dataElementId?: string | null;
  code?: string | null;
  description?: string | null;
  customTextKey?: string | null;
  source?: string;
}

export class HttpError extends Error {
  readonly status: number;
  constructor(message: string, status: number) {
    super(message);
    this.status = status;
  }
}

export class AppApi {
  readonly appBase: string;
  private readonly token: string;
  constructor(appBase: string, token: string) {
    this.appBase = appBase.replace(/\/$/, '');
    this.token = token;
  }

  private async req(method: string, rel: string, accept = 'application/json', body?: string): Promise<Response> {
    const headers: Record<string, string> = { Authorization: `Bearer ${this.token}`, Accept: accept };
    if (body !== undefined) headers['Content-Type'] = 'application/json';
    return fetch(`${this.appBase}/${rel.replace(/^\//, '')}`, { method, headers, body });
  }

  private async json<T>(method: string, rel: string, body?: string): Promise<T> {
    const r = await this.req(method, rel, 'application/json', body);
    const text = await r.text();
    if (!r.ok) throw new HttpError(`${method} ${rel} answered ${r.status}: ${text.slice(0, 300)}`, r.status);
    return (text ? JSON.parse(text) : null) as T;
  }

  createInstance(partyId: string): Promise<Instance> {
    return this.json('POST', `instances?instanceOwnerPartyId=${encodeURIComponent(partyId)}`);
  }
  instance(id: string): Promise<Instance> {
    return this.json('GET', `instances/${id}`);
  }
  dataJson(instanceId: string, dataId: string): Promise<unknown> {
    return this.json('GET', `instances/${instanceId}/data/${dataId}`);
  }
  async dataBytes(instanceId: string, dataId: string): Promise<Uint8Array> {
    const r = await this.req('GET', `instances/${instanceId}/data/${dataId}`, '*/*');
    if (!r.ok) throw new HttpError(`GET data ${dataId} answered ${r.status}`, r.status);
    return new Uint8Array(await r.arrayBuffer());
  }
  validate(instanceId: string): Promise<ValidationIssue[]> {
    return this.json('GET', `instances/${instanceId}/validate`);
  }
  options(optionsId: string): Promise<{ value: unknown; label: string }[]> {
    return this.json('GET', `api/options/${encodeURIComponent(optionsId)}`);
  }
}
