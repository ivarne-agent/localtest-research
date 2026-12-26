// The seam between what a step means and how a given app frontend is operated. Step handlers only talk to a Driver;
// each app-lib / app-frontend major has an implementation, chosen by detect.ts from the running app.
import type { Page } from 'playwright-core';
import type { Json } from '../document.ts';

/** The frontend does not show the page (hidden by an expression, or not in the current page order). */
export class PageHidden extends Error {}

export interface ErrorReportEntry {
  message: string;
  /** The component the entry links to (indexed id inside repeating groups), when it links to one. */
  componentId?: string;
}

export interface FillHints {
  /** The component's layout definition, for type-specific details (formatting, options). */
  component?: Record<string, unknown>;
  /** The dataModelBindings key the value is for (components with several bindings: Address, the lookups). */
  bindingKey?: string;
  /** The supplied values of the component's other bindings, by key (a person lookup needs the surname beside the ssn). */
  siblings?: Record<string, Json | undefined>;
}

export interface Driver {
  readonly name: string;
  readonly page: Page;
  /** Open the instance in the app frontend, on the task's given page when one is named. */
  openInstance(instanceId: string, task: string, pageId?: string): Promise<void>;
  /** Go to a page of the task the frontend shows. */
  gotoPage(task: string, pageId: string): Promise<void>;
  currentPage(): Promise<string | undefined>;
  /** Whether the component (indexed id) is rendered and visible on the current page. */
  isVisible(componentId: string): Promise<boolean>;
  /** Make row `row` of the repeating group (in the rows `outer` of the groups around it) exist and be open for editing. */
  ensureRow(groupId: string, outer: number[], row: number, firstChildId: string): Promise<void>;
  /**
   * Delete row `row` (every row when undefined) of the repeating group in the rows `outer` of the groups around it,
   * with the row's delete button (confirming the frontend's warning when it asks). Fails when the group offers none.
   */
  deleteRow(groupId: string, outer: number[], row: number | undefined): Promise<void>;
  /**
   * The payment task: open it (the frontend starts the payment and sends the browser to the provider's page, or shows
   * its pay button), act on the provider's page as the payer (the stack's Nets Easy fake: #nets-pay, #nets-cancel,
   * #nets-fail) and, unless declined, wait until the browser is back on the app. Returns the fake's state shown.
   */
  pay(instanceId: string, task: string, outcome: 'paid' | 'cancelled' | 'declined'): Promise<string>;
  /** Click the button with this visible name (the payment page's next button), when one is shown. */
  clickByName(name: RegExp): Promise<boolean>;
  /** Select tab `tab` (its position) of the Tabs component `tabsId`. */
  selectTab(tabsId: string, tab: number): Promise<void>;
  /** Close the group row editors that are open, keeping what was entered. */
  closeRows(): Promise<void>;
  fill(componentType: string, componentId: string, value: Json, hints?: FillHints): Promise<void>;
  /** Upload files with an upload component; with `tags`, choose each file's tag (FileUploadWithTag, FileUpload with optionsId). */
  upload(componentId: string, files: string[], tags?: (string | undefined)[]): Promise<void>;
  /** The validation messages shown at a component. */
  componentMessages(componentId: string): Promise<string[]>;
  /** The error report shown after a failed submit, null when none is shown. */
  errorReport(): Promise<ErrorReportEntry[] | null>;
  /** Click the button a component renders. */
  click(componentId: string): Promise<void>;
  /** Click the default confirm button of a confirmation task without layouts. */
  clickDefaultAction(action: string): Promise<boolean>;
  hasText(text: string): Promise<boolean>;
  /** Wait until the frontend has saved what was entered. */
  waitForSaved(): Promise<void>;
}

export interface DriverOptions {
  appBase: string;
  /** Appended as frontendVersion=… to the app URL, for apps that do not bundle the app frontend (in-repo test apps). */
  frontendVersion?: string;
  timeoutMs: number;
}
