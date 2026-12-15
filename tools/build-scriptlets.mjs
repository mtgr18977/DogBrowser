// Builds adblock-rust resources (scriptlets) from uBlock Origin's sources.
//
// adblock-rust can inject uBlock Origin scriptlets (the "+js(...)" filters that remove
// YouTube video ads, among others), but it needs them as a JSON array of resources.
// uBlock Origin ships them as ES modules, so this script imports them and converts.
// It runs in CI (see .github/workflows/build.yml); the output ships next to DogBrowser.exe.
//
// Usage: node tools/build-scriptlets.mjs <uBlock>/src/js/resources/scriptlets.js out.json
//
// Output entries: { name, aliases, kind: { mime }, content (base64), dependencies, permission }
//   - names ending in ".fn" are helper functions (mime "fn/javascript"), only used as dependencies
//   - "requiresTrust" scriptlets get permission 1, the trusted bit Dog Browser grants to
//     uBlock Origin's own lists (see DOG_TRUSTED_PERMISSION in native/dogblock).
//
// The scriptlets are GPLv3 (uBlock Origin contributors); the About page credits them.

import { writeFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { pathToFileURL } from 'node:url';

const [, , src, out] = process.argv;
if (!src || !out) {
    console.error('usage: node build-scriptlets.mjs <path/to/scriptlets.js> <out.json>');
    process.exit(2);
}

const { builtinScriptlets } = await import(pathToFileURL(resolve(src)).href);
if (!Array.isArray(builtinScriptlets) || builtinScriptlets.length === 0) {
    console.error('no scriptlets found: did uBlock Origin change its layout?');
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

writeFileSync(out, JSON.stringify(resources));
console.log(`wrote ${resources.length} resources (${resources.filter(r => r.permission).length} trusted) to ${out}`);
