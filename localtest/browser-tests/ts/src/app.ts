// What the runner knows about an app: its metadata and each task's layout set, read from an app checkout (--app-dir)
// or from the running app's API. Both give the same model, so field resolution does not care where it came from.
import { existsSync, readdirSync, readFileSync, statSync } from 'node:fs';
import path from 'node:path';
import { parseJsonc } from './jsonc.ts';
import type { Component, LayoutSet, Page } from './layout.ts';

export interface DataType {
  id: string;
  taskId?: string;
  taskIds?: string[];
  allowedContentTypes?: string[] | null;
  maxCount?: number;
  appLogic?: { classRef?: string; autoCreate?: boolean } | null;
}

export interface AppMetadata {
  id: string;
  org: string;
  dataTypes: DataType[];
  altinnNugetVersion?: string;
}

export interface AppSource {
  /** Where the model came from, for messages. */
  describe(): string;
  metadata(): Promise<AppMetadata>;
  layoutSet(taskId: string): Promise<LayoutSet | undefined>;
}

export function isFormDataType(dt: DataType): boolean {
  return !!dt.appLogic?.classRef;
}

interface PageSettings {
  order?: string[];
  /** Page groups (navigation groups): their `order` lists one after the other are the page order. */
  groups?: { order?: string[] }[];
}

export function pageOrder(pages: PageSettings | undefined): string[] | undefined {
  if (pages?.order?.length) return pages.order;
  const fromGroups = (pages?.groups ?? []).flatMap((g) => g.order ?? []);
  return fromGroups.length ? fromGroups : undefined;
}

function pagesFrom(order: string[] | undefined, layouts: Record<string, unknown>): Page[] {
  const names = order && order.length ? order : Object.keys(layouts);
  return names
    .filter((n) => layouts[n] !== undefined)
    .map((n) => {
      const l = layouts[n] as { data?: { layout?: Component[] } };
      return { id: n, components: l?.data?.layout ?? [] };
    });
}

/** The App folder of a checkout: the folder itself when it has config/applicationmetadata.json, else its App/. */
export function appFolder(dir: string): string {
  if (existsSync(path.join(dir, 'config', 'applicationmetadata.json'))) return dir;
  const inner = path.join(dir, 'App');
  if (existsSync(path.join(inner, 'config', 'applicationmetadata.json'))) return inner;
  throw new Error(`${dir}: no config/applicationmetadata.json here or in App/`);
}

export class DirectorySource implements AppSource {
  readonly app: string;
  constructor(dir: string) {
    this.app = appFolder(dir);
  }
  describe(): string {
    return `app checkout ${this.app}`;
  }
  private read(rel: string): unknown {
    return parseJsonc(readFileSync(path.join(this.app, rel), 'utf8'));
  }
  async metadata(): Promise<AppMetadata> {
    return this.read('config/applicationmetadata.json') as AppMetadata;
  }
  private loadSet(folder: string, id: string, dataType?: string): LayoutSet {
    const dir = path.join(this.app, 'ui', folder);
    const settings = existsSync(path.join(dir, 'Settings.json'))
      ? (this.read(path.join('ui', folder, 'Settings.json')) as { pages?: PageSettings; defaultDataType?: string })
      : {};
    const layouts: Record<string, unknown> = {};
    const ldir = path.join(dir, 'layouts');
    if (existsSync(ldir)) {
      for (const f of readdirSync(ldir).filter((f) => f.endsWith('.json')).sort()) {
        layouts[f.slice(0, -5)] = this.read(path.join('ui', folder, 'layouts', f));
      }
    }
    return { id, defaultDataType: settings.defaultDataType ?? dataType, pages: pagesFrom(pageOrder(settings.pages), layouts) };
  }
  async layoutSet(taskId: string): Promise<LayoutSet | undefined> {
    const setsFile = path.join(this.app, 'ui', 'layout-sets.json');
    if (existsSync(setsFile)) {
      // v8 compatibility: app-lib 8 maps tasks to layout sets in ui/layout-sets.json; v9 names the folder after the task.
      const sets = (this.read('ui/layout-sets.json') as { sets: { id: string; dataType?: string; tasks?: string[] }[] }).sets;
      const s = sets.find((x) => x.tasks?.includes(taskId));
      return s ? this.loadSet(s.id, taskId, s.dataType) : undefined;
    }
    const dir = path.join(this.app, 'ui', taskId);
    if (existsSync(dir) && statSync(dir).isDirectory()) return this.loadSet(taskId, taskId);
    return undefined;
  }
}

export class HttpSource implements AppSource {
  private readonly base: string;
  private readonly fetchJson: (url: string) => Promise<{ status: number; body: unknown }>;
  private meta?: AppMetadata;
  constructor(appBase: string, fetchJson: (url: string) => Promise<{ status: number; body: unknown }>) {
    this.base = appBase.replace(/\/$/, '');
    this.fetchJson = fetchJson;
  }
  describe(): string {
    return `the running app at ${this.base}`;
  }
  async metadata(): Promise<AppMetadata> {
    if (!this.meta) {
      const url = `${this.base}/api/v1/applicationmetadata`;
      const r = await this.fetchJson(url).catch((e: Error) => {
        throw new Error(`cannot reach the app at ${url}: ${(e.cause as Error | undefined)?.message ?? e.message}`);
      });
      if (r.status !== 200) throw new Error(`GET ${url} answered ${r.status}; is the app running and registered with the stack?`);
      this.meta = r.body as AppMetadata;
    }
    return this.meta;
  }
  async layoutSet(taskId: string): Promise<LayoutSet | undefined> {
    let setId = taskId;
    let dataType: string | undefined;
    const major = Number((await this.metadata()).altinnNugetVersion?.split('.')[0] ?? '9');
    if (major < 9) {
      // v8 compatibility: app-lib 8 serves the task → layout set mapping at api/layoutsets; v9 names sets after tasks.
      const r = await this.fetchJson(`${this.base}/api/layoutsets`);
      const sets = (r.body as { sets?: { id: string; dataType?: string; tasks?: string[] }[] } | null)?.sets ?? [];
      const s = sets.find((x) => x.tasks?.includes(taskId));
      if (!s) return undefined;
      setId = s.id;
      dataType = s.dataType;
    }
    const settings = await this.fetchJson(`${this.base}/api/layoutsettings/${encodeURIComponent(setId)}`);
    const layouts = await this.fetchJson(`${this.base}/api/layouts/${encodeURIComponent(setId)}`);
    if (layouts.status !== 200 || !layouts.body) return undefined;
    // Served as text (the app passes the file through), so it may need parsing; comments are allowed in it.
    const rawSettings = settings.status === 200 ? settings.body : {};
    const s = (typeof rawSettings === 'string' ? parseJsonc(rawSettings) : rawSettings) as { pages?: PageSettings; defaultDataType?: string };
    const body = typeof layouts.body === 'string' ? (parseJsonc(layouts.body) as Record<string, unknown>) : (layouts.body as Record<string, unknown>);
    return { id: taskId, defaultDataType: s?.defaultDataType ?? dataType, pages: pagesFrom(pageOrder(s?.pages), body) };
  }
}

/** Caches layout sets and answers questions the steps ask about the app. */
export class AppModel {
  readonly source: AppSource;
  private readonly sets = new Map<string, LayoutSet | undefined>();
  private meta?: AppMetadata;
  constructor(source: AppSource) {
    this.source = source;
  }
  async metadata(): Promise<AppMetadata> {
    return (this.meta ??= await this.source.metadata());
  }
  async dataType(id: string): Promise<DataType> {
    const dt = (await this.metadata()).dataTypes.find((d) => d.id === id);
    if (!dt) throw new Error(`data type ${id} is not in applicationmetadata.json (${this.source.describe()})`);
    return dt;
  }
  async layoutSet(taskId: string): Promise<LayoutSet> {
    if (!this.sets.has(taskId)) this.sets.set(taskId, await this.source.layoutSet(taskId));
    const s = this.sets.get(taskId);
    if (!s) throw new Error(`no layout set for task ${taskId} in ${this.source.describe()}`);
    return s;
  }
}

/** The org/app id of an app checkout. */
export function appIdOf(dir: string): string {
  return (parseJsonc(readFileSync(path.join(appFolder(dir), 'config', 'applicationmetadata.json'), 'utf8')) as AppMetadata).id;
}
