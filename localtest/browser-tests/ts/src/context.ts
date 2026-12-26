// What a test run carries from step to step.
import type { Browser, BrowserContext, Page } from 'playwright-core';
import type { AppApi, Instance } from './api.ts';
import type { AppModel } from './app.ts';
import type { Json } from './document.ts';
import type { Driver, DriverOptions } from './drivers/driver.ts';
import type { FakeSet } from './fakes.ts';

export interface User {
  userId: number;
  partyId: string;
  token: string;
  authenticationLevel?: number;
}

export interface RunContext {
  origin: string;
  appId: string;
  appBase: string;
  testDir: string;
  model: AppModel;
  browser: Browser;
  context: BrowserContext;
  page: Page;
  driver: Driver;
  driverOptions: DriverOptions;
  user?: User;
  api?: AppApi;
  instance?: Instance;
  /** Per form data type: everything the steps supplied so far, merged. */
  supplied: Map<string, Json>;
  /** Per attachment data type: the file names uploaded so far. */
  uploaded: Map<string, string[]>;
  /** Per attachment data type: the tags chosen for uploaded files, by file name. */
  uploadedTags: Map<string, { name: string; tag: string }[]>;
  /** Per data type: paths the data-driven fill found no visible component for, with the reason. */
  unfilled: Map<string, Map<string, string>>;
  timeoutMs: number;
  /** Where this test's failure artifacts go. */
  artifactsDir?: string;
  /** The test's fakes (its top-level `fakes`, changed by `fake` steps) and the requests they got. */
  fakes: FakeSet;
  /** Notes for the step's result line (what was skipped, what was assumed). */
  notes: string[];
}

export class StepFailure extends Error {}
