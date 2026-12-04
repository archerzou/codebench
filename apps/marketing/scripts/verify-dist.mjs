// postbuild guard — fails the build if anything secret from ../../problems reached dist/ (FE-13, QY-04).
// A local, always-on version of the REA check RA-06 (build plan Appendix D). The secret material — reference
// lines, hidden-test values, schema/seed/plan data from EVERY problem.yaml — comes from hidden-fragments.mjs,
// which the REA audit (scripts/rea-audit.ps1) uses too.
import { readdir, readFile } from 'node:fs/promises';
import { existsSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { defaultProblemsDir, loadHiddenMaterial } from './hidden-fragments.mjs';

const distDir = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../dist');
const TEXT_EXTENSIONS = new Set(['.html', '.xml', '.js', '.mjs', '.css', '.json', '.txt', '.svg']);

async function* walk(dir) {
  for (const entry of await readdir(dir, { withFileTypes: true })) {
    const full = path.join(dir, entry.name);
    if (entry.isDirectory()) yield* walk(full);
    else yield full;
  }
}

async function main() {
  if (!existsSync(distDir)) throw new Error('dist/ not found — run astro build first');

  const { secrets } = await loadHiddenMaterial(defaultProblemsDir);

  const findings = [];
  let files = 0;
  for await (const file of walk(distDir)) {
    if (file.endsWith('.map')) findings.push(`${path.relative(distDir, file)}: source map shipped (FE-14)`);
    if (!TEXT_EXTENSIONS.has(path.extname(file))) continue;
    files++;
    // Compare against the decoded text as well, so HTML-escaped code (&lt; &gt; &amp; &quot;) is caught.
    const raw = await readFile(file, 'utf8');
    const text = raw + '\n' + raw.replace(/&lt;/g, '<').replace(/&gt;/g, '>').replace(/&quot;/g, '"').replace(/&#39;/g, "'").replace(/&amp;/g, '&');
    for (const { slug, fragment } of secrets) {
      if (text.includes(fragment)) findings.push(`${path.relative(distDir, file)}: contains hidden material of '${slug}': ${fragment.slice(0, 60)}`);
    }
  }

  if (findings.length > 0) {
    console.error(`verify-dist: FAILED — ${findings.length} finding(s):\n  ${findings.join('\n  ')}`);
    process.exit(1);
  }
  console.log(`verify-dist: ok — ${files} files scanned against ${secrets.length} secret fragments, no source maps`);
}

main().catch((error) => {
  console.error(`verify-dist: ${error.message}`);
  process.exit(1);
});
