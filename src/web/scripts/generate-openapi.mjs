import { readFile, writeFile } from 'node:fs/promises';
import openapiTS, { astToString, COMMENT_HEADER } from 'openapi-typescript';

const args = process.argv.slice(2);
let edition = 'full';
let source;

for (const arg of args) {
  if (arg.startsWith('--edition=')) {
    edition = arg.slice('--edition='.length);
  } else if (!source) {
    source = arg;
  }
}

source ??= 'http://localhost:5010/openapi/v1.json';
const snapshotPath = edition === 'framework' ? 'openapi.framework.json' : 'openapi.json';
const typesPath =
  edition === 'framework'
    ? 'src/api/openapi.framework.generated.ts'
    : 'src/api/openapi.generated.ts';

let document;
if (/^https?:\/\//i.test(source)) {
  const response = await fetch(source, { signal: AbortSignal.timeout(15000) });
  if (!response.ok) throw new Error(`OpenAPI request failed: ${response.status} ${source}`);
  document = await response.json();
} else {
  document = JSON.parse(await readFile(source, 'utf8'));
}
delete document.servers;
const snapshot = JSON.stringify(document, null, 2) + '\n';
const types = await openapiTS(document);
await writeFile(snapshotPath, snapshot);
await writeFile(typesPath, COMMENT_HEADER + astToString(types));
