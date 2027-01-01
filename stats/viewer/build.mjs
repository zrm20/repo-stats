import { copyFile } from 'node:fs/promises';
import { build } from 'esbuild';

await build({ entryPoints: ['app.tsx'], bundle: true, minify: true, outdir: 'dist', jsx: 'automatic' });
await copyFile('index.html', 'dist/index.html');
