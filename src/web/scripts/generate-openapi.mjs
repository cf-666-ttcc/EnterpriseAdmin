import { readFile, writeFile } from 'node:fs/promises';
import openapiTS, { astToString, COMMENT_HEADER } from 'openapi-typescript';

const source = process.argv[2] ?? 'http://localhost:5010/openapi/v1.json';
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
await writeFile('openapi.json', snapshot);
await writeFile('src/api/openapi.generated.ts', COMMENT_HEADER + astToString(types));
