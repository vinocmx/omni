// tsc (moduleResolution "Bundler") leaves the generated code's extensionless relative imports as they are; Node's ESM loader needs
// explicit extensions. This rewrites relative specifiers in the emitted .js/.d.ts to point at the real file. Usage: node fix-esm.mjs <dir>
import { readdirSync, readFileSync, writeFileSync, statSync, existsSync } from 'node:fs';
import { join, dirname, resolve } from 'node:path';

const root = resolve(process.argv[2] ?? 'dist');

function* walk(dir) {
  for (const name of readdirSync(dir)) {
    const p = join(dir, name);
    if (statSync(p).isDirectory()) yield* walk(p);
    else if (p.endsWith('.js') || p.endsWith('.d.ts')) yield p;
  }
}

function fix(file, spec) {
  if (/\.(js|mjs|json)$/.test(spec)) return spec;
  const base = resolve(dirname(file), spec);
  if (existsSync(base + '.js')) return spec + '.js';
  if (existsSync(join(base, 'index.js'))) return spec.replace(/\/$/, '') + '/index.js';
  return spec;
}

let changed = 0;
for (const file of walk(root)) {
  const src = readFileSync(file, 'utf8');
  const out = src.replace(/(\bfrom\s*|\bimport\s*\(\s*|\bimport\s+)(['"])(\.{1,2}\/[^'"]*|\.{1,2})\2/g, (m, pre, q, spec) => {
    const fixed = fix(file, spec);
    return fixed === spec ? m : `${pre}${q}${fixed}${q}`;
  });
  if (out !== src) {
    writeFileSync(file, out);
    changed++;
  }
}
console.log(`fix-esm: rewrote imports in ${changed} files under ${root}`);
