// Builds adblock-rust resources (scriptlets and redirect bodies) from uBlock Origin's sources.
//
// adblock-rust can inject uBlock Origin scriptlets (the "+js(...)" filters that remove
// YouTube video ads, among others), but it needs them as a JSON array of resources.
// uBlock Origin ships them as ES modules, so this script imports them and converts.
// The redirect bodies are the harmless files ("noop.js", a 1x1 image, a fake analytics.js) that
// "redirect=" filters put in place of an ad, so that the site does not break without it.
// It runs in CI (see .github/workflows/build.yml); the output ships next to DogBrowser.exe.
//
// Usage: node tools/build-scriptlets.mjs <uBlock checkout> out.json
//
// Output entries: { name, aliases, kind: { mime }, content (base64), dependencies, permission }
//   - names ending in ".fn" are helper functions (mime "fn/javascript"), only used as dependencies
//   - "requiresTrust" scriptlets get permission 1, the trusted bit Dog Browser grants to
//     uBlock Origin's own lists (see DOG_TRUSTED_PERMISSION in native/dogblock).
//
// Both are GPLv3 (uBlock Origin contributors); the About page credits them.

import { readFileSync, writeFileSync } from 'node:fs';
import { extname, join, resolve } from 'node:path';
import { pathToFileURL } from 'node:url';

const [, , src, out] = process.argv;
if (!src || !out) {
    console.error('usage: node build-scriptlets.mjs <uBlock checkout> <out.json>');
    process.exit(2);
}

const load = path => import(pathToFileURL(resolve(src, path)).href);
const { builtinScriptlets } = await load('src/js/resources/scriptlets.js');
const { default: redirects } = await load('src/js/redirect-resources.js');
if (!Array.isArray(builtinScriptlets) || builtinScriptlets.length === 0) {
    console.error('no scriptlets found: did uBlock Origin change its layout?');
    process.exit(1);
}
if (!(redirects instanceof Map) || redirects.size === 0) {
    console.error('no redirect resources found: did uBlock Origin change its layout?');
    process.exit(1);
}

const resources = builtinScriptlets.map(s => {
    const isFn = s.name.endsWith('.fn');
    const entry = {
        name: s.name,
        aliases: s.aliases ?? [],
        kind: { mime: isFn ? 'fn/javascript' : 'application/javascript' },
        content: Buffer.from(s.fn.toString(), 'utf8').toString('base64'),
    };
    if (s.dependencies?.length) entry.dependencies = s.dependencies;
    if (s.requiresTrust) entry.permission = 1;
    return entry;
});

// The types adblock-rust knows. A file of any other type stops the build instead of going out mislabeled.
const mimes = {
    '': 'text/plain', // "empty"
    '.css': 'text/css', '.gif': 'image/gif', '.html': 'text/html', '.js': 'application/javascript',
    '.json': 'application/json', '.mp3': 'audio/mp3', '.mp4': 'video/mp4', '.png': 'image/png',
    '.txt': 'text/plain', '.xml': 'text/xml',
};
const scriptletCount = resources.length;
for (const [name, { alias, params, requiresTrust }] of redirects) {
    if (params) continue; // click2load.html needs the extension's own pages
    const mime = mimes[extname(name)];
    if (!mime) throw new Error(`${name}: unknown type`);
    const entry = {
        name,
        aliases: alias ? [alias].flat() : [],
        kind: { mime },
        content: readFileSync(join(src, 'src/web_accessible_resources', name)).toString('base64'),
    };
    if (requiresTrust) entry.permission = 1;
    resources.push(entry);
}

writeFileSync(out, JSON.stringify(resources));
console.log(`wrote ${scriptletCount} scriptlets and ${resources.length - scriptletCount} redirect bodies (${resources.filter(r => r.permission).length} trusted) to ${out}`);
