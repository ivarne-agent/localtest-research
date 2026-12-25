// Choosing the driver from the running app: applicationmetadata's altinnNugetVersion is the app-lib version the app
// was built with, and the app-lib major decides which app frontend it serves.
import type { Page } from 'playwright-core';
import type { AppMetadata } from '../app.ts';
import type { Driver, DriverOptions } from './driver.ts';
import { V8Driver } from './v8.ts';
import { V9Driver } from './v9.ts';

export function appLibMajor(meta: AppMetadata): number | undefined {
  const m = /^(\d+)\./.exec(meta.altinnNugetVersion ?? '');
  return m ? Number(m[1]) : undefined;
}

export const DRIVERS: Record<string, (page: Page, opts: DriverOptions) => Driver> = {
  v9: (page, opts) => new V9Driver(page, opts),
  v8: (page, opts) => new V8Driver(page, opts),
};

export function driverKey(meta: AppMetadata, override?: string): { key: string; note?: string } {
  if (override) {
    if (!DRIVERS[override]) throw new Error(`unknown driver ${override}; known: ${Object.keys(DRIVERS).join(', ')}`);
    return { key: override, note: 'chosen with --driver' };
  }
  const major = appLibMajor(meta);
  if (major === undefined) return { key: 'v9', note: `no altinnNugetVersion in applicationmetadata; assuming v9` };
  if (major >= 9) return { key: 'v9' };
  return { key: 'v8' };
}
