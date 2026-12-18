#!/usr/bin/env node
/**
 * EnterpriseAdmin F13 Module Scaffold CLI (Developer-only tool).
 *
 * - Default mode is read-only preview; disk writes occur ONLY when --apply is explicitly supplied.
 * - Single-entity CRUD skeleton only; zero production endpoints, menus, or runtime dependencies.
 * - Deterministic output: no timestamps, random IDs, or machine absolute paths in generated output.
 * - Batch preflight checks ALL naming, reserved words, workspace boundaries, symlinks, and collisions
 *   before writing a single byte. Never overwrites existing files and never silently swallows errors.
 */

import fs from 'node:fs';
import path from 'node:path';
import { parseArgs } from 'node:util';
import {
  DEFAULT_TEMPLATE_VERSION,
  FIELD_TYPES,
  SCAFFOLD_TOOL_NAME,
  SUPPORTED_EDITIONS,
  SUPPORTED_FIELD_TYPE_NAMES,
  SUPPORTED_TEMPLATE_VERSIONS,
} from './scaffold/constants.mjs';
import {
  preflightPlannedFiles,
  resolveTargetWorkspace,
  validateAndNormalizeSpec,
} from './scaffold/validator.mjs';
import { renderBackendFiles } from './scaffold/templates/backend.mjs';
import { renderFrontendFiles } from './scaffold/templates/frontend.mjs';
import { buildRegistrationPlan } from './scaffold/patches.mjs';

const USAGE = `
${SCAFFOLD_TOOL_NAME} — EnterpriseAdmin F13 Single-Entity CRUD Module Scaffold CLI

Usage:
  node scripts/scaffold-module.mjs [command] --spec <spec.json> [options]

Commands:
  preview              Validate and preview planned files, registration patches, and contracts (DEFAULT)
  validate             Validate spec and target workspace preflight checks only (read-only)
  generate             Preview by default; pass --apply to write files to --target

Options:
  --spec <file>               Path to versioned module spec JSON file (required)
  --target <dir>              Target workspace directory (default: current directory ".")
  --template-version <ver>    Template version override (default: spec.templateVersion or "${DEFAULT_TEMPLATE_VERSION}")
  --module <key>              Optional override for module.key
  --entity <PascalName>       Optional override for entity.name
  --apply                     Explicitly write planned files to disk (ONLY mode that writes)
  --show-patches              Include manual registration patch previews in text output
  --json                      Emit deterministic JSON report
  --list-templates            List supported template versions and exit
  --list-field-types          List supported finite field types and exit
  -h, --help                  Show this help message

Examples:
  node scripts/scaffold-module.mjs preview --spec docs/examples/scaffold-sample.spec.json --show-patches
  node scripts/scaffold-module.mjs validate --spec docs/examples/scaffold-sample.spec.json --target ./tmp-sandbox
  node scripts/scaffold-module.mjs generate --spec docs/examples/scaffold-sample.spec.json --target ./tmp-sandbox --apply
`.trim();

function parseCliArgs(argv) {
  const { values, positionals } = parseArgs({
    args: argv,
    allowPositionals: true,
    strict: true,
    options: {
      spec: { type: 'string' },
      target: { type: 'string', default: '.' },
      'template-version': { type: 'string' },
      module: { type: 'string' },
      entity: { type: 'string' },
      apply: { type: 'boolean', default: false },
      'show-patches': { type: 'boolean', default: false },
      json: { type: 'boolean', default: false },
      'list-templates': { type: 'boolean', default: false },
      'list-field-types': { type: 'boolean', default: false },
      help: { type: 'boolean', short: 'h', default: false },
    },
  });

  if (positionals.length > 1) {
    throw new Error(`Unexpected extra positional arguments: ${positionals.slice(1).join(', ')}`);
  }

  const command = positionals[0] ?? 'preview';
  if (!['preview', 'validate', 'generate'].includes(command)) {
    throw new Error(`Unknown command "${command}". Expected one of: preview, validate, generate.`);
  }

  if (values.apply && command === 'validate') {
    throw new Error('Cannot combine --apply with "validate". Use "generate --apply" to write files.');
  }
  if (values.apply && command === 'preview') {
    throw new Error('Cannot combine --apply with "preview". Use "generate --apply" to write files.');
  }

  return { command, values };
}

function loadSpecFile(specArg) {
  if (!specArg || !specArg.trim()) {
    throw new Error('Missing required option: --spec <file>.');
  }
  const specPath = path.resolve(specArg);
  if (!fs.existsSync(specPath)) {
    throw new Error(`Spec file not found: ${specArg}`);
  }
  const stat = fs.lstatSync(specPath);
  if (!stat.isFile()) {
    throw new Error(`Spec path is not a regular file: ${specArg}`);
  }
  const rawText = fs.readFileSync(specPath, 'utf8');
  return JSON.parse(rawText);
}

/**
 * Ensures every directory segment under workspaceRoot exists without traversing symlinks.
 */
function ensureSafeParentDirs(workspaceRoot, relativePath) {
  const segments = relativePath.split('/').slice(0, -1);
  let cursor = workspaceRoot;
  for (const seg of segments) {
    cursor = path.join(cursor, seg);
    if (fs.existsSync(cursor)) {
      const st = fs.lstatSync(cursor);
      if (st.isSymbolicLink()) {
        throw new Error(`Refusing to traverse symbolic link directory during write: "${seg}".`);
      }
      if (!st.isDirectory()) {
        throw new Error(`Expected directory but found non-directory during write: "${seg}".`);
      }
    } else {
      fs.mkdirSync(cursor);
    }
  }
}

function applyPlannedFiles(workspaceRoot, plannedFiles) {
  const written = [];
  const remaining = plannedFiles.map((f) => f.relativePath);

  for (const file of plannedFiles) {
    const fullPath = path.resolve(workspaceRoot, ...file.relativePath.split('/'));
    try {
      ensureSafeParentDirs(workspaceRoot, file.relativePath);
      // 'wx' guarantees atomic exclusive create (never overwrites an existing file).
      fs.writeFileSync(fullPath, file.content, { encoding: 'utf8', flag: 'wx' });
      written.push(file.relativePath);
      remaining.shift();
    } catch (err) {
      const failure = new Error(
        `Failed writing "${file.relativePath}": ${err instanceof Error ? err.message : String(err)}`,
      );
      failure.cause = err;
      failure.writtenFiles = written;
      failure.failedFile = file.relativePath;
      failure.unwrittenFiles = remaining;
      throw failure;
    }
  }

  return written;
}

function formatTextReport(report, showPatches) {
  const lines = [];
  lines.push(`[${SCAFFOLD_TOOL_NAME}] Mode: ${report.mode} | Template: ${report.templateVersion} | Edition: ${report.edition}`);
  lines.push(`Module: ${report.module.key} (${report.module.namespace}) | Entity: ${report.entity.name} (${report.entity.pluralName})`);
  lines.push(`Route: ${report.module.routePath} | ComponentKey: ${report.module.componentKey} | API: ${report.entity.apiBasePath}`);
  lines.push('');

  lines.push(`Planned Files (${report.plannedFiles.length}):`);
  for (const f of report.plannedFiles) {
    lines.push(`  [CREATE] ${f.relativePath} (${f.layer}, ${f.bytes} bytes) — ${f.purpose}`);
  }
  lines.push('');

  lines.push('Permissions & Menus (Default Denied / Production Menu Off / No Auto Role Grants):');
  for (const p of report.registration.permissions) {
    lines.push(`  - Permission: ${p.code} (SupportsDataScope=${p.supportsDataScope}, AutoGrantedRoles=[])`);
  }
  for (const m of report.registration.menus) {
    const extra = m.path ? ` -> ${m.path} (${m.componentKey})` : ` (parent=${m.parentCode})`;
    lines.push(`  - ${m.type}: ${m.code}${extra} [perm=${m.permissionCode}, EnabledInProductionMenuByDefault=false]`);
  }
  lines.push('');

  lines.push(`Manual Shared File Registrations Required (${report.registration.manualRegistrations.length}) — NOT Auto-Edited:`);
  for (const reg of report.registration.manualRegistrations) {
    lines.push(`  - ${reg.file} [${reg.category}]`);
    lines.push(`    ${reg.summary}`);
    if (showPatches) {
      lines.push('    --- Patch Preview ---');
      for (const patchLine of reg.patchPreview.split('\n')) {
        lines.push(`    ${patchLine}`);
      }
    }
  }
  lines.push('');

  lines.push('Database Migration (NOT Executed by Scaffold; Review Entity Mapping First):');
  lines.push(`  - Table: ${report.registration.migrationGuidance.tableName}`);
  for (const cmd of report.registration.migrationGuidance.commandsAfterReview) {
    lines.push(`  - Command: ${cmd}`);
  }
  lines.push(`  - Note: ${report.registration.migrationGuidance.exclusionSafetyNote}`);
  lines.push('');

  lines.push('Contract Entrypoints (Use Existing Build-Time OpenAPI + generate-openapi.mjs):');
  lines.push(`  - API Prefix: ${report.registration.contractEntrypoints.openApiRoutePrefix}`);
  lines.push(`  - Full Snapshot/Types: ${report.registration.contractEntrypoints.fullEdition.snapshotFile}, ${report.registration.contractEntrypoints.fullEdition.generatedTypesFile}`);
  lines.push(`  - Framework Snapshot/Types: ${report.registration.contractEntrypoints.frameworkEdition.snapshotFile}, ${report.registration.contractEntrypoints.frameworkEdition.generatedTypesFile}`);
  lines.push(`  - Post-Merge Check Note: ${report.registration.contractEntrypoints.postMergeModuleContractVerification.note}`);

  if (report.mode === 'preview') {
    lines.push('');
    lines.push('Dry-run preview complete: 0 files written. Re-run with "generate --apply" to write files.');
  } else if (report.mode === 'applied') {
    lines.push('');
    lines.push(`Applied successfully: ${report.writtenFiles.length} file(s) written. Shared registration files were NOT modified.`);
  }

  return lines.join('\n');
}

function main() {
  let parsed;
  try {
    parsed = parseCliArgs(process.argv.slice(2));
  } catch (err) {
    console.error(`[${SCAFFOLD_TOOL_NAME}] Argument error: ${err instanceof Error ? err.message : String(err)}`);
    console.error('Run with --help for usage.');
    process.exit(1);
  }

  const { command, values } = parsed;

  if (values.help) {
    console.log(USAGE);
    process.exit(0);
  }

  if (values['list-templates']) {
    const out = {
      tool: SCAFFOLD_TOOL_NAME,
      defaultTemplateVersion: DEFAULT_TEMPLATE_VERSION,
      supportedTemplateVersions: SUPPORTED_TEMPLATE_VERSIONS,
      supportedEditions: SUPPORTED_EDITIONS,
    };
    console.log(values.json ? JSON.stringify(out, null, 2) : `Supported template versions: ${SUPPORTED_TEMPLATE_VERSIONS.join(', ')} (default: ${DEFAULT_TEMPLATE_VERSION})`);
    process.exit(0);
  }

  if (values['list-field-types']) {
    if (values.json) {
      console.log(JSON.stringify({ supportedFieldTypes: FIELD_TYPES }, null, 2));
    } else {
      console.log('Supported finite field types:');
      for (const name of SUPPORTED_FIELD_TYPE_NAMES) {
        const info = FIELD_TYPES[name];
        console.log(`  - ${name}: C#=${info.csType}, DTO=${info.dtoType}, TS=${info.tsType}, PG=${info.pgType}`);
      }
    }
    process.exit(0);
  }

  // 1. Validate target workspace root
  const targetCheck = resolveTargetWorkspace(values.target);
  if (!targetCheck.ok) {
    emitFailure(values.json, 'preflight-failed', targetCheck.issues);
    process.exit(1);
  }

  // 2. Load and validate spec
  let rawSpec;
  try {
    rawSpec = loadSpecFile(values.spec);
  } catch (err) {
    emitFailure(values.json, 'spec-load-failed', [
      { code: 'SPEC_LOAD_ERROR', target: values.spec ?? '--spec', message: err instanceof Error ? err.message : String(err) },
    ]);
    process.exit(1);
  }

  const specResult = validateAndNormalizeSpec(rawSpec, {
    templateVersionOverride: values['template-version'],
    moduleKeyOverride: values.module,
    entityNameOverride: values.entity,
    workspaceRoot: targetCheck.workspaceRoot,
  });

  if (!specResult.ok) {
    emitFailure(values.json, 'validation-failed', specResult.issues);
    process.exit(1);
  }

  const spec = specResult.normalized;

  // 3. Render deterministic file batch in memory
  const plannedFiles = [
    ...renderBackendFiles(spec),
    ...renderFrontendFiles(spec),
  ].sort((a, b) => a.relativePath.localeCompare(b.relativePath, 'en'));

  // 4. Preflight EVERY planned path (boundary, symlink, collision, no-overwrite) BEFORE writing anything
  const fsPreflight = preflightPlannedFiles(targetCheck.workspaceRoot, plannedFiles);
  if (!fsPreflight.ok) {
    emitFailure(values.json, 'preflight-failed', fsPreflight.issues);
    process.exit(1);
  }

  const registration = buildRegistrationPlan(spec);
  const mode = command === 'validate' ? 'validated' : values.apply ? 'applied' : 'preview';

  const baseReport = {
    ok: true,
    tool: SCAFFOLD_TOOL_NAME,
    mode,
    templateVersion: spec.templateVersion,
    edition: spec.module.edition,
    module: {
      key: spec.module.key,
      namespace: spec.module.namespace,
      routePath: spec.module.routePath,
      componentKey: spec.module.componentKey,
      permissionPrefix: spec.module.permissionPrefix,
    },
    entity: {
      name: spec.entity.name,
      pluralName: spec.entity.pluralName,
      apiBasePath: spec.entity.apiBasePath,
      tableName: spec.entity.tableName,
      errorPrefix: spec.entity.errorPrefix,
      softDelete: spec.entity.softDelete,
    },
    plannedFiles: plannedFiles.map((f) => ({
      relativePath: f.relativePath,
      layer: f.layer,
      bytes: Buffer.byteLength(f.content, 'utf8'),
      purpose: f.purpose,
    })),
    writtenFiles: [],
    registration,
  };

  if (command === 'validate') {
    if (values.json) {
      console.log(JSON.stringify(baseReport, null, 2));
    } else {
      console.log(
        `[${SCAFFOLD_TOOL_NAME}] Validation and workspace preflight passed for module "${spec.module.key}" (${plannedFiles.length} planned files, 0 written).`,
      );
    }
    process.exit(0);
  }

  if (!values.apply) {
    console.log(values.json ? JSON.stringify(baseReport, null, 2) : formatTextReport(baseReport, values['show-patches']));
    process.exit(0);
  }

  // 5. Explicit --apply mode: write files atomically with full written/unwritten error reporting
  try {
    const writtenFiles = applyPlannedFiles(targetCheck.workspaceRoot, plannedFiles);
    const appliedReport = { ...baseReport, writtenFiles };
    console.log(values.json ? JSON.stringify(appliedReport, null, 2) : formatTextReport(appliedReport, values['show-patches']));
  } catch (err) {
    const failureReport = {
      ok: false,
      tool: SCAFFOLD_TOOL_NAME,
      mode: 'apply-failed',
      error: err instanceof Error ? err.message : String(err),
      failedFile: err?.failedFile ?? null,
      writtenFiles: err?.writtenFiles ?? [],
      unwrittenFiles: err?.unwrittenFiles ?? [],
      note: 'Write aborted on first error. Pre-existing repository files were not deleted or overwritten.',
    };
    if (values.json) {
      console.error(JSON.stringify(failureReport, null, 2));
    } else {
      console.error(`[${SCAFFOLD_TOOL_NAME}] Apply failed: ${failureReport.error}`);
      console.error(`  Written (${failureReport.writtenFiles.length}): ${failureReport.writtenFiles.join(', ') || '(none)'}`);
      console.error(`  Unwritten (${failureReport.unwrittenFiles.length}): ${failureReport.unwrittenFiles.join(', ') || '(none)'}`);
      console.error(`  Note: ${failureReport.note}`);
    }
    process.exit(1);
  }
}

function emitFailure(asJson, stage, issues) {
  if (asJson) {
    console.error(JSON.stringify({ ok: false, tool: SCAFFOLD_TOOL_NAME, stage, issues }, null, 2));
    return;
  }
  console.error(`[${SCAFFOLD_TOOL_NAME}] Failed (${stage}) with ${issues.length} issue(s):`);
  for (const issue of issues) {
    console.error(`  - [${issue.code}] ${issue.target}: ${issue.message}`);
  }
}

main();
