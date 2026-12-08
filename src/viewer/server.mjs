import { spawn } from 'node:child_process';
import { existsSync, readFileSync } from 'node:fs';
import { createServer } from 'node:http';
import { join } from 'node:path';
import { parseArgs } from 'node:util';
import { readProfiles } from './data.mjs';

const usage = 'Usage: repo-stats-viewer [--db PATH] [--port PORT] [--no-open]';
const host = '127.0.0.1';

function start() {
  const { values } = parseArgs({ options: {
    db: { type: 'string' }, port: { type: 'string', default: '0' },
    'no-open': { type: 'boolean' }, help: { type: 'boolean', short: 'h' }
  } });
  if (values.help) return console.log(usage);

  const db = values.db ?? (process.platform === 'win32' && process.env.LOCALAPPDATA
    ? join(process.env.LOCALAPPDATA, 'RepoStats', 'stats.db') : null);
  if (!db) throw new Error('Provide a tracer database with --db PATH.');
  if (!existsSync(db)) throw new Error(`No tracer database found at ${db}.`);
  const port = Number(values.port);
  if (!/^\d+$/.test(values.port) || port > 65535) throw new Error('Port must be between 0 and 65535.');

  const assets = new Map([
    ['/', ['index.html', 'text/html; charset=utf-8']],
    ['/app.js', ['app.js', 'text/javascript; charset=utf-8']],
    ['/app.css', ['app.css', 'text/css; charset=utf-8']]
  ].map(([url, [file, type]]) => [url, { type, body: readFileSync(new URL(`./dist/${file}`, import.meta.url)) }]));

  const server = createServer((request, response) => {
    response.setHeader('Cache-Control', 'no-store');
    response.setHeader('X-Content-Type-Options', 'nosniff');
    response.setHeader('Cross-Origin-Resource-Policy', 'same-origin');
    if (request.headers.host !== `${host}:${server.address().port}` || request.method !== 'GET') {
      response.writeHead(403).end();
    } else if (request.url === '/api/profiles') {
      response.setHeader('Content-Type', 'application/json; charset=utf-8');
      try {
        response.end(JSON.stringify(readProfiles(db)));
      } catch (error) {
        console.error(error.message);
        response.writeHead(500).end(JSON.stringify({ error: 'Could not read the tracer database. Check the server output and try again.' }));
      }
    } else {
      const asset = assets.get(request.url);
      if (asset) response.writeHead(200, { 'Content-Type': asset.type }).end(asset.body);
      else response.writeHead(404).end();
    }
  });
  server.on('error', error => {
    console.error(error.message);
    process.exitCode = 1;
  });
  server.listen(port, host, () => {
    const url = `http://${host}:${server.address().port}/`;
    console.log(`R.E.P.O. Stats is listening at ${url}`);
    if (!values['no-open']) {
      const [command, ...args] = process.platform === 'win32'
        ? ['rundll32.exe', 'url.dll,FileProtocolHandler']
        : [process.platform === 'darwin' ? 'open' : 'xdg-open'];
      const browser = spawn(command, [...args, url], { stdio: 'ignore', detached: true });
      browser.on('error', () => console.log(`Open ${url} in your browser.`));
      browser.unref();
    }
  });
}

try {
  start();
} catch (error) {
  console.error(error.code === 'ENOENT' ? 'Viewer build is missing. Run npm run build first.' : error.message);
  process.exitCode = 1;
}
