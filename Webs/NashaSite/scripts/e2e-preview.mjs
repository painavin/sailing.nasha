/*
 * Module Name
 *
 *      e2e-preview.mjs
 *
 * Abstract
 *
 *      Starts `astro preview` for the Playwright web server and keeps this
 *      process alive for as long as the server runs. Astro 7 can put the
 *      preview server into the background and exit at once, which Playwright
 *      reads as "the web server exited early"; here the process stays up, and
 *      stops the background server when asked to stop.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { spawn, spawnSync } from 'node:child_process';

const port = process.argv[2] ?? '4400';
const astro = ['exec', 'astro'];

function stopBackgroundServer() {
  spawnSync('pnpm', [...astro, 'preview', 'stop'], { stdio: 'ignore' });
}

const child = spawn('pnpm', [...astro, 'preview', '--port', port], {
  stdio: 'inherit',
});

let stopping = false;
for (const signal of ['SIGINT', 'SIGTERM']) {
  process.on(signal, () => {
    stopping = true;
    child.kill(signal);
    stopBackgroundServer();
    process.exit(0);
  });
}

child.on('exit', (code) => {
  if (stopping) return;
  // Exit 0 right after "Preview server running" means Astro moved the server to
  // the background: stay up.
  if (code === 0) {
    setInterval(() => undefined, 1 << 30);
    return;
  }
  process.exit(code ?? 1);
});
