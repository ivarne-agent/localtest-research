// Resolving data model fields to the layout components bound to them (../../spec/semantics.md, "Resolving a field").
// Pure: works on a task's layout set as data, from an app checkout or from the running app's API.

export interface Component {
  id: string;
  type: string;
  dataModelBindings?: Record<string, string | { field: string; dataType?: string }>;
  children?: string[];
  readOnly?: unknown;
  hidden?: unknown;
  action?: string;
  actions?: { id?: string; type?: string }[];
  mode?: string;
  [key: string]: unknown;
}

export interface Page {
  id: string;
  components: Component[];
}

export interface LayoutSet {
  /** The task the set is for; in v9 the folder name. */
  id: string;
  defaultDataType?: string;
  pages: Page[];
}

/** Component types the data-driven fill knows how to operate, compared case-insensitively. */
export const FILLABLE_TYPES = [
  'Input', 'TextArea', 'Dropdown', 'RadioButtons', 'Checkboxes', 'Datepicker', 'MultipleSelect',
  'TimePicker', 'Address', 'PersonLookup', 'OrganisationLookup', 'OrganizationLookup',
];

/**
 * The binding of a lookup component that starts the lookup; its other bindings are set by the frontend from the
 * registry's answer, so they are not entered (the stored check compares them).
 */
export const LOOKUP_KEY: Record<string, string> = { personlookup: 'ssn', organisationlookup: 'orgnr', organizationlookup: 'orgnr' };
const GROUP_TYPES = ['RepeatingGroup'];

export function isType(c: Component, ...types: string[]): boolean {
  return types.some((t) => t.toLowerCase() === c.type.toLowerCase());
}

export interface BindingTarget {
  key: string;
  dataType: string | undefined;
  field: string;
}

export function bindingTargets(c: Component, defaultDataType: string | undefined): BindingTarget[] {
  return Object.entries(c.dataModelBindings ?? {}).flatMap(([key, b]) => {
    if (typeof b === 'string') return [{ key, dataType: defaultDataType, field: b }];
    if (b && typeof b === 'object' && typeof b.field === 'string') return [{ key, dataType: b.dataType ?? defaultDataType, field: b.field }];
    return [];
  });
}

/** `page:child` (multi-page groups) → `child`. */
function childId(ref: string): string {
  return ref.replace(/^\d+:/, '');
}

export interface GroupRef {
  groupId: string;
  /** The list the group is bound to, without indices. */
  field: string;
}

export interface Candidate {
  componentId: string;
  componentType: string;
  page: string;
  pageIndex: number;
  componentIndex: number;
  /** Index of the outermost component on the page that holds this one (itself when top level), for fill order. */
  topIndex: number;
  bindingKey: string;
  /** Repeating groups around the component, outermost first. */
  groups: GroupRef[];
  /** Tabs around the component (outside repeating groups), outermost first. */
  tabs?: TabRef[];
  fillable: boolean;
  /** Why it is not fillable, when it is not. */
  reason?: string;
}

interface Located {
  component: Component;
  page: Page;
  pageIndex: number;
  componentIndex: number;
  parents: Component[];
}

/** A tab of a `Tabs` component a component sits in: the tab must be selected for the component to show. */
export interface TabRef {
  tabsId: string;
  /** The tab's position among the component's tabs. */
  tab: number;
}

function locateAll(set: LayoutSet): Located[] {
  const out: Located[] = [];
  set.pages.forEach((page, pageIndex) => {
    const parentOf = new Map<string, Component>();
    for (const c of page.components) for (const ch of c.children ?? []) parentOf.set(childId(ch), c);
    for (const c of page.components) {
      if (!isType(c, 'Tabs')) continue;
      for (const tab of (c.tabs as { children?: string[] }[] | undefined) ?? []) for (const ch of tab.children ?? []) parentOf.set(childId(ch), c);
    }
    page.components.forEach((component, componentIndex) => {
      const parents: Component[] = [];
      let p = parentOf.get(component.id);
      while (p && !parents.includes(p)) {
        parents.unshift(p);
        p = parentOf.get(p.id);
      }
      out.push({ component, page, pageIndex, componentIndex, parents });
    });
  });
  return out;
}

/** The tabs around a component, outermost first. */
function tabsOf(l: Located): TabRef[] {
  const out: TabRef[] = [];
  const chain = [...l.parents, l.component];
  for (let i = 0; i < chain.length - 1; i++) {
    const p = chain[i];
    if (!isType(p, 'Tabs')) continue;
    const id = chain[i + 1].id;
    const tab = ((p.tabs as { children?: string[] }[] | undefined) ?? []).findIndex((x) => (x.children ?? []).some((c) => childId(c) === id));
    if (tab >= 0) out.push({ tabsId: p.id, tab });
  }
  return out;
}

function groupsOf(l: Located, defaultDataType: string | undefined): GroupRef[] {
  return l.parents
    .filter((p) => isType(p, ...GROUP_TYPES))
    .map((p) => ({ groupId: p.id, field: bindingTargets(p, defaultDataType).find((b) => b.key === 'group')?.field ?? '' }));
}

/**
 * Every component in the set bound to `field` (no indices) of `dataType`, in page order then layout order. A
 * component is fillable when its type is one the fill knows and it is not statically read-only.
 */
export function resolveField(set: LayoutSet, dataType: string, field: string): Candidate[] {
  const located = locateAll(set);
  const out: Candidate[] = [];
  for (const l of located) {
    const top = l.parents[0] ?? l.component;
    const topIndex = l.page.components.indexOf(top);
    for (const b of bindingTargets(l.component, set.defaultDataType)) {
      if (b.dataType !== dataType || b.field !== field) continue;
      if (isType(l.component, ...GROUP_TYPES)) continue;
      const typeOk = FILLABLE_TYPES.some((t) => isType(l.component, t));
      const readOnly = l.component.readOnly === true;
      out.push({
        componentId: l.component.id,
        componentType: l.component.type,
        page: l.page.id,
        pageIndex: l.pageIndex,
        componentIndex: l.componentIndex,
        topIndex,
        bindingKey: b.key,
        groups: groupsOf(l, set.defaultDataType),
        ...(tabsOf(l).length ? { tabs: tabsOf(l) } : {}),
        fillable: typeOk && !readOnly,
        reason: !typeOk ? `component type ${l.component.type} is not filled from data` : readOnly ? 'read-only' : undefined,
      });
    }
  }
  return out;
}

/** The repeating groups bound to the list `field` (no indices) of `dataType`. */
export function resolveGroup(set: LayoutSet, dataType: string, field: string): Candidate[] {
  const out: Candidate[] = [];
  for (const l of locateAll(set)) {
    if (!isType(l.component, ...GROUP_TYPES)) continue;
    const b = bindingTargets(l.component, set.defaultDataType).find((x) => x.key === 'group');
    if (!b || b.dataType !== dataType || b.field !== field) continue;
    const top = l.parents[0] ?? l.component;
    out.push({
      componentId: l.component.id, componentType: l.component.type, page: l.page.id, pageIndex: l.pageIndex,
      componentIndex: l.componentIndex, topIndex: l.page.components.indexOf(top), bindingKey: 'group',
      groups: groupsOf(l, set.defaultDataType), fillable: true,
    });
  }
  return out;
}

/** The id the frontend gives a component in a repeating group row: `child-0`, `child-0-1` for nested rows. */
export function indexedId(componentId: string, rows: number[]): string {
  return [componentId, ...rows].join('-');
}

export interface Placed {
  componentId: string;
  componentType: string;
  page: string;
  pageIndex: number;
}

function find(set: LayoutSet, pred: (c: Component) => boolean, last = false): Placed | undefined {
  const all = locateAll(set).filter((l) => pred(l.component));
  const l = last ? all[all.length - 1] : all[0];
  return l && { componentId: l.component.id, componentType: l.component.type, page: l.page.id, pageIndex: l.pageIndex };
}

/** The upload component for an attachment data type: a FileUpload(WithTag) whose id is the data type id. */
export function findAttachmentComponent(set: LayoutSet, dataTypeId: string): Placed | undefined {
  return find(set, (c) => isType(c, 'FileUpload', 'FileUploadWithTag') && (c.id === dataTypeId || c.dataTypeId === dataTypeId));
}

/**
 * The submit button: the last `Button` without `mode` (or mode submit) in page order; in a task without one, the last
 * `ActionButton` for the process actions that move a data task on, `confirm` or `sign` (apps that send with them).
 */
export function findSubmitButton(set: LayoutSet): Placed | undefined {
  return findSubmitButtons(set)[0];
}

/** Every submit button candidate, the preferred first (last in page order), for when a page is hidden. */
export function findSubmitButtons(set: LayoutSet): Placed[] {
  const all = (pred: (c: Component) => boolean) =>
    locateAll(set).filter((l) => pred(l.component)).reverse()
      .map((l) => ({ componentId: l.component.id, componentType: l.component.type, page: l.page.id, pageIndex: l.pageIndex }));
  const buttons = all((c) => isType(c, 'Button') && (c.mode === undefined || c.mode === 'submit'));
  return buttons.length ? buttons : all((c) => isType(c, 'ActionButton') && (c.action === 'confirm' || c.action === 'sign'));
}

/** The button that performs a process action or server action. */
export function findActionButton(set: LayoutSet, action: string): Placed | undefined {
  return (
    find(set, (c) => isType(c, 'ActionButton') && c.action === action) ??
    find(set, (c) => isType(c, 'CustomButton') && (c.actions ?? []).some((a) => a.id === action)) ??
    (action === 'sign' ? find(set, (c) => isType(c, 'SigningActions')) : undefined) ??
    (action === 'confirm' ? find(set, (c) => isType(c, 'Button') && c.mode === 'confirm') : undefined)
  );
}

export function findComponent(set: LayoutSet, componentId: string): Placed | undefined {
  const base = componentId.replace(/(-\d+)+$/, '');
  return find(set, (c) => c.id === componentId) ?? find(set, (c) => c.id === base);
}

/** The tabs around a component (by id, outermost first), to select before it can be seen. */
export function tabsAround(set: LayoutSet, componentId: string): TabRef[] {
  const l = locateAll(set).find((x) => x.component.id === componentId);
  return l ? tabsOf(l) : [];
}
