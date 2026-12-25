// v8 compatibility: the whole file. App-lib 8 apps load the released app frontend v4 from altinncdn.no, which routes
// with the URL hash (#/instance/...) and renders some components differently. Remove this driver when v8 apps are gone.
//
// Status: a stub. It shares the v9 driver and overrides only what is known to differ (routing). It has not been run
// against a v8 app; component-level differences (the v4 Dropdown, file upload and error report markup) are expected
// and must be added here, each marked, when a v8 app is tested.
import { V9Driver } from './v9.ts';

export class V8Driver extends V9Driver {
  override readonly name: string = 'v8 (app-lib 8, app frontend v4) [stub, unverified]';

  // v8 compatibility: frontend v4 uses hash routing, so instance and page URLs live after #.
  protected override instanceUrl(instanceId: string, task: string, pageId?: string): string {
    const p = pageId ? `/${encodeURIComponent(pageId)}` : '';
    return `${this.opts.appBase}/${this.query()}#/instance/${instanceId}/${task}${p}`;
  }

  // v8 compatibility: the page is in the hash, not the path.
  override async currentPage(): Promise<string | undefined> {
    const m = /#\/instance\/\d+\/[0-9a-f-]{36}\/[^/]+\/([^/?#]+)/.exec(this.page.url());
    return m ? decodeURIComponent(m[1]) : undefined;
  }

  // v8 compatibility: with hash routing, changing the hash navigates inside the loaded app.
  override async gotoPage(task: string, pageId: string): Promise<void> {
    if ((await this.currentPage()) === pageId) return;
    await this.waitForSaved();
    const m = /#\/instance\/(\d+\/[0-9a-f-]{36})/.exec(this.page.url());
    if (!m) throw new Error(`not on an instance: ${this.page.url()}`);
    await this.page.evaluate((u) => (window.location.href = u), this.instanceUrl(m[1], task, pageId));
    await this.waitForForm();
  }
}
