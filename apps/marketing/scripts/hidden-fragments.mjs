// What must never reach a browser, from EVERY ../../problems/*/problem.yaml (live grader or not).
// Shared by scripts/verify-dist.mjs (marketing build guard) and the REA audit (scripts/rea-audit.ps1, RA-06/RA-07):
//   node scripts/hidden-fragments.mjs   → prints { secrets: [{ slug, kind, fragment }], hiddenTestNames: [{ slug, name }],
//                                                  visibleTestNames: [{ slug, name }] }
//
// secrets (substring matches, ≥ MIN_LENGTH chars to avoid false positives):
//   - reference-solution lines that aren't also in the public starter / signature / statement
//   - hidden tests' args, expected values and expected exceptions (JSON-serialised)
//   - database schema / seed SQL / model lines, plan rules
// hiddenTestNames: names of hidden tests (the API returns only the hidden *count* before a submission).
import { readdir, readFile } from 'node:fs/promises';
import { existsSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { parse } from 'yaml';

export const MIN_LENGTH = 16;

const lines = (text) =>
  typeof text === 'string' ? text.replace(/\r\n?/g, '\n').split('\n').map((l) => l.trim()) : [];

function secretsOf(slug, problem) {
  const publicText = new Set([...lines(problem.starter), ...lines(problem.statement), problem.signature?.trim()]);
  const secrets = [];
  const add = (kind, fragment) => secrets.push({ slug, kind, fragment });

  for (const line of lines(problem.reference)) {
    if (line.length >= MIN_LENGTH && !publicText.has(line)) add('reference', line);
  }
  for (const test of Array.isArray(problem.tests) ? problem.tests : []) {
    if (test?.hidden !== true) continue;
    for (const value of [test.args, test.expected, test.expectedException]) {
      if (value === undefined) continue;
      const json = JSON.stringify(value);
      if (json.length >= MIN_LENGTH) add('hidden-test-value', json);
    }
  }
  for (const [kind, field] of [['schema', problem.schema], ['seed-sql', problem.seedSql], ['model', problem.model]]) {
    for (const line of lines(field)) if (line.length >= MIN_LENGTH) add(kind, line);
  }
  if (problem.planRules !== undefined) {
    const json = JSON.stringify(problem.planRules);
    if (json.length >= MIN_LENGTH) add('plan-rules', json);
  }
  return secrets;
}

/** Reads every problems/<slug>/problem.yaml under `problemsDir`. */
export async function loadHiddenMaterial(problemsDir) {
  const secrets = [];
  const hiddenTestNames = [];
  const visibleTestNames = [];   // public; lets RA-07 compare a problem response's test list exactly
  for (const folder of await readdir(problemsDir, { withFileTypes: true })) {
    const file = path.join(problemsDir, folder.name, 'problem.yaml');
    if (!folder.isDirectory() || !existsSync(file)) continue;
    const problem = parse(await readFile(file, 'utf8'));
    secrets.push(...secretsOf(folder.name, problem));
    for (const test of Array.isArray(problem.tests) ? problem.tests : []) {
      if (typeof test?.name !== 'string') continue;
      (test.hidden === true ? hiddenTestNames : visibleTestNames).push({ slug: folder.name, name: test.name });
    }
  }
  return { secrets, hiddenTestNames, visibleTestNames };
}

export const defaultProblemsDir = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../../../problems');

// CLI: print the material as JSON (consumed by scripts/rea-audit.ps1).
if (process.argv[1] && pathToFileURL(path.resolve(process.argv[1])).href === import.meta.url) {
  loadHiddenMaterial(process.argv[2] ?? defaultProblemsDir)
    .then((material) => process.stdout.write(JSON.stringify(material)))
    .catch((error) => {
      console.error(`hidden-fragments: ${error.message}`);
      process.exit(1);
    });
}
