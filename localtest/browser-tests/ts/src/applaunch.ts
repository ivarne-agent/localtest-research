// Starting and stopping the app under test through studioctl, the stack's own way to run an app, so ports, the
// front door's registration, process or container mode and v8/v9 setups stay studioctl's. The runner starts the app
// with the environment a test's fakes need, restarts it when the next test needs another environment, and stops what
// it started (spec/semantics.md, "The app").
import { execFile } from 'node:child_process';

export interface LaunchOptions {
  appDir: string;
  /** studioctl's run mode: process (default) or container. */
  mode: 'process' | 'container';
  runtimeVersion?: string;
  /** Container mode: run this image (studioctl run --image-tag, --skip-build) instead of building one. */
  image?: string;
  /** Extra environment for every start (--app-env), below the fakes' variables. */
  extraEnv: Record<string, string>;
  startupTimeoutS?: number;
  studioctl: string;
  log: (line: string) => void;
}

export type ProbeApp = (appId: string) => Promise<boolean>;

/** studioctl run's arguments for one start. The fakes' variables last, so they win over --app-env. */
export function runArgs(opts: LaunchOptions, env: Record<string, string>, skipBuild: boolean): string[] {
  const args = ['run', '-p', opts.appDir, '-d', '--json', '--mode', opts.mode];
  if (opts.runtimeVersion) args.push('--runtime-version', opts.runtimeVersion);
  if (opts.startupTimeoutS) args.push('--startup-timeout', `${opts.startupTimeoutS}s`);
  if (opts.image) args.push('--image-tag', opts.image, '--skip-build');
  else if (skipBuild) args.push('--skip-build');
  for (const [k, v] of Object.entries({ ...opts.extraEnv, ...env }).sort(([a], [b]) => a.localeCompare(b))) args.push('--env', `${k}=${v}`);
  return args;
}

/** Two environments are the same start when they have the same keys and values. */
export function envKey(env: Record<string, string>): string {
  return JSON.stringify(Object.entries(env).sort(([a], [b]) => a.localeCompare(b)));
}

export class AppLauncher {
  private running?: { appId: string; key: string };
  private built = false;

  private readonly opts: LaunchOptions;
  private readonly probe: ProbeApp;

  constructor(opts: LaunchOptions, probe: ProbeApp) {
    this.opts = opts;
    this.probe = probe;
  }

  /**
   * Makes sure appId runs with exactly env: nothing when the runner started it so already, a restart when the
   * environment differs, a start otherwise. An app that answers but was not started by this run is refused: its
   * environment cannot be set.
   */
  async ensure(appId: string, env: Record<string, string>): Promise<void> {
    const key = envKey(env);
    if (this.running?.appId === appId && this.running.key === key) return;
    if (this.running) await this.stop();
    else if (await this.probe(appId)) {
      throw new Error(
        `${appId} is already running and was not started by this run, so the runner cannot set its environment: stop it ` +
          `(${this.opts.studioctl} stop -p ${this.opts.appDir}) and run again, or pass --app-running to test the running app ` +
          `(tests that declare fakes then fail)`,
      );
    }
    const vars = Object.keys(env);
    this.opts.log(`app: starting ${appId} (${this.opts.mode})${vars.length ? ` with ${vars.join(', ')}` : ''}${this.built ? ', no rebuild' : ''}`);
    const started = Date.now();
    await this.exec(runArgs(this.opts, env, this.built));
    this.built = true;
    this.running = { appId, key };
    this.opts.log(`app: ${appId} ready (${((Date.now() - started) / 1000).toFixed(1)} s)`);
  }

  async stop(): Promise<void> {
    if (!this.running) return;
    const { appId } = this.running;
    this.running = undefined;
    await this.exec(['stop', '-p', this.opts.appDir]).catch((e) => this.opts.log(`warning: could not stop ${appId}: ${(e as Error).message}`));
  }

  private exec(args: string[]): Promise<string> {
    return new Promise((resolve, reject) => {
      execFile(this.opts.studioctl, args, { encoding: 'utf8', maxBuffer: 16 << 20 }, (err, stdout, stderr) => {
        if (err) reject(new Error(`${this.opts.studioctl} ${args.slice(0, 1).join(' ')} failed: ${(stderr || stdout || err.message).trim().split('\n').slice(-8).join('\n  ')}`));
        else resolve(stdout);
      });
    });
  }
}
