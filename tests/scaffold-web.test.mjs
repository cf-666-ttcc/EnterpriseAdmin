import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import test from 'node:test';
import { repositoryRoot, startScaffoldServer } from '../scripts/scaffold-web/server.mjs';

test('local scaffold web UI previews safely and requires confirmation before writing', { timeout: 30_000 }, async () => {
  const target = fs.mkdtempSync(path.join(os.tmpdir(), 'enterprise-admin-scaffold-test-'));
  const { server, url } = await startScaffoldServer({ port: 0, root: repositoryRoot });

  try {
    const page = await fetch(url);
    assert.equal(page.status, 200);
    assert.match(await page.text(), /模块生成器/);
    assert.equal((await fetch(`${url}/app.js`)).status, 200);
    const stylesheet = await (await fetch(`${url}/style.css`)).text();
    assert.doesNotMatch(stylesheet, /@import|https?:\/\//);

    const metadataResponse = await fetch(`${url}/api/metadata`);
    const metadata = await metadataResponse.json();
    assert.equal(metadataResponse.status, 200);
    assert.equal(metadata.workspaceRoot, repositoryRoot);

    const specPath = path.join(repositoryRoot, 'docs', 'examples', 'scaffold-sample.spec.json');
    const spec = JSON.parse(fs.readFileSync(specPath, 'utf8'));
    const blockedOrigin = await fetch(`${url}/api/scaffold`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', Origin: 'http://attacker.invalid', 'Sec-Fetch-Site': 'cross-site' },
      body: JSON.stringify({ action: 'preview', spec, target }),
    });
    assert.equal(blockedOrigin.status, 403);

    const unconfirmedGenerate = await fetch(`${url}/api/scaffold`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ action: 'generate', spec, target }),
    });
    assert.equal(unconfirmedGenerate.status, 400);
    assert.deepEqual(fs.readdirSync(target), []);

    const previewResponse = await fetch(`${url}/api/scaffold`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ action: 'preview', spec, target }),
    });
    const preview = await previewResponse.json();
    assert.equal(previewResponse.status, 200);
    assert.equal(preview.report.ok, true);
    assert.equal(preview.report.plannedFiles.length, 16);
    assert.deepEqual(fs.readdirSync(target), []);

    const generateResponse = await fetch(`${url}/api/scaffold`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ action: 'generate', confirmed: true, spec, target }),
    });
    const generated = await generateResponse.json();
    assert.equal(generateResponse.status, 200);
    assert.equal(generated.report.mode, 'applied');
    assert.equal(generated.report.writtenFiles.length, 16);
    const generatedModulePath = path.join(target, 'src', 'server', 'EnterpriseAdmin.Api', 'Modules', 'SampleContracts', 'SampleContractsModule.cs');
    assert.ok(fs.existsSync(generatedModulePath));
    const generatedModule = fs.readFileSync(generatedModulePath, 'utf8');

    const repeatedGenerateResponse = await fetch(`${url}/api/scaffold`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ action: 'generate', confirmed: true, spec, target }),
    });
    const repeatedGenerate = await repeatedGenerateResponse.json();
    assert.equal(repeatedGenerate.report.ok, false);
    assert.equal(fs.readFileSync(generatedModulePath, 'utf8'), generatedModule);
  } catch (error) {
    console.error(error);
    throw error;
  } finally {
    server.closeAllConnections();
    server.close();
    fs.rmSync(target, { recursive: true, force: true });
  }
});
