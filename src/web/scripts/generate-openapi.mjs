import { writeFile } from 'node:fs/promises';
import openapiTS, { astToString, COMMENT_HEADER } from 'openapi-typescript';

const url = process.argv[2] ?? 'http://localhost:5010/openapi/v1.json';
const response = await fetch(url, { signal: AbortSignal.timeout(15000) });
if (!response.ok) throw new Error(`OpenAPI request failed: ${response.status} ${url}`);
const document = await response.json();
delete document.servers;
const snapshot = JSON.stringify(document, null, 2) + '\n';
const types = await openapiTS(document);
await writeFile('openapi.json', snapshot);
await writeFile('src/api/openapi.generated.ts', COMMENT_HEADER + astToString(types));
