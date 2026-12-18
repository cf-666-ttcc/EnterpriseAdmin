import { existsSync, globSync, readdirSync, readFileSync } from 'node:fs';
import path from 'node:path';
import { parseArgs } from 'node:util';
import ts from 'typescript';

const { values } = parseArgs({ options: { 'locales-dir': { type: 'string' }, 'src-dir': { type: 'string' } } });
const srcDir = path.resolve(values['src-dir'] ?? path.join(import.meta.dirname, '../src'));
const localesDir = path.resolve(values['locales-dir'] ?? path.join(srcDir, 'shared/i18n/locales'));
// A standalone locale copy must not be checked against the application's unrelated source tree.
const scanSource = !values['locales-dir'] || Boolean(values['src-dir']);

const BASE_LOCALE = 'zh-CN';
const TARGET_LOCALE = 'en-US';

function extractPlaceholders(text) {
  const found = new Set();
  for (const match of text.matchAll(/\{(\w+)\}/g)) {
    found.add(match[1]);
  }
  return [...found].sort();
}

const errors = [];
const catalog = new Map();
const examples = {
  assets: /^(?:modules\.name\.assets$|errors\.ASSET_\w+$)/,
  expenses: /^(?:modules\.name\.expenses$|errors\.EXPENSE_\w+$|jobs\.label\.Expense(?:Import|Export)$|notifications\.expense\..+)/,
};

function location(file, offset) {
  const { line, character } = file.getLineAndCharacterOfPosition(offset);
  return `${path.relative(process.cwd(), file.fileName).replaceAll('\\', '/')}:${line + 1}:${character + 1}`;
}

function checkSyntax(file, mod) {
  for (const diagnostic of file.parseDiagnostics) {
    errors.push(`${location(file, diagnostic.start)} [module=${mod}] ${ts.flattenDiagnosticMessageText(diagnostic.messageText, '\n')}`);
  }
}

function unwrap(node) {
  while (node && (ts.isParenthesizedExpression(node) || ts.isAsExpression(node) || ts.isSatisfiesExpression(node))) {
    node = node.expression;
  }
  return node;
}

// Read the default object without executing a module supplied via --locales-dir.
function readMessages(fileName, mod, locale, example) {
  const file = ts.createSourceFile(fileName, readFileSync(fileName, 'utf8'), ts.ScriptTarget.Latest, true);
  checkSyntax(file, mod);
  let object = unwrap(file.statements.find(s => ts.isExportAssignment(s) && !s.isExportEquals)?.expression);
  if (object && ts.isIdentifier(object)) {
    const declarations = file.statements.filter(ts.isVariableStatement).flatMap(s => s.declarationList.declarations);
    object = unwrap(declarations.find(d => d.name.text === object.text)?.initializer);
  }
  const messages = new Map();
  if (!object || !ts.isObjectLiteralExpression(object)) {
    errors.push(`${location(file, 0)} [module=${mod}] Expected a default export of Record<string, string>`);
    return messages;
  }
  for (const prop of object.properties) {
    const at = `${location(file, prop.getStart())} [module=${mod}]`;
    if (!ts.isPropertyAssignment(prop) || !ts.isStringLiteralLike(prop.name)) {
      errors.push(`${at} Expected a static message key and value`);
      continue;
    }
    const key = prop.name.text;
    const value = unwrap(prop.initializer);
    const ownKey = key.startsWith(`${mod}.`) && key.length > mod.length + 1;
    if (!ownKey && !example?.test(key)) {
      errors.push(`${at} Key "${key}" in ${locale} must start with "${mod}." or be an allowed module key`);
    }
    if (!ts.isStringLiteralLike(value) || !value.text.trim()) {
      errors.push(`${at} Empty or non-string value for key "${key}" in ${locale}`);
      continue;
    }
    if (messages.has(key)) errors.push(`${at} Duplicate key "${key}" in ${locale}`);
    messages.set(key, { at, params: extractPlaceholders(value.text) });
  }
  return messages;
}

const bundles = new Map();
for (const locale of [BASE_LOCALE, TARGET_LOCALE]) {
  for (const entry of readdirSync(path.join(localesDir, locale), { withFileTypes: true })) {
    if (entry.isFile() && entry.name.endsWith('.ts')) {
      bundles.set(entry.name.slice(0, -3), localesDir);
    }
  }
}
if (scanSource) {
  for (const mod of Object.keys(examples)) {
    const dir = path.join(srcDir, 'features', mod);
    if (existsSync(dir)) {
      if (bundles.has(mod)) errors.push(`[module=${mod}] Example messages must live in features/${mod}/locales`);
      bundles.set(mod, path.join(dir, 'locales'));
    }
  }
}

for (const [mod, dir] of bundles) {
  const example = dir === localesDir ? undefined : examples[mod];
  const [base, target] = [BASE_LOCALE, TARGET_LOCALE].map(locale => {
    const relative = example ? `${locale}.ts` : `${locale}/${mod}.ts`;
    const file = path.join(dir, relative);
    if (!existsSync(file)) {
      errors.push(`${dir} [module=${mod}] Missing ${relative}`);
      return;
    }
    return readMessages(file, mod, locale, example);
  });
  if (!base || !target) continue;
  for (const [key, entry] of base) {
    const translated = target.get(key);
    if (!translated) {
      errors.push(`${entry.at} Missing ${TARGET_LOCALE} translation for key "${key}"`);
    } else if (entry.params.join(',') !== translated.params.join(',')) {
      errors.push(`${translated.at} Placeholder mismatch for key "${key}": ${BASE_LOCALE}={${entry.params}} vs ${TARGET_LOCALE}={${translated.params}}`);
    }
    if (catalog.has(key)) errors.push(`${entry.at} Duplicate key "${key}" also in ${catalog.get(key).at}`);
    catalog.set(key, entry);
  }
  for (const [key, entry] of target) {
    if (!base.has(key)) errors.push(`${entry.at} Extra ${TARGET_LOCALE} key "${key}" not present in ${BASE_LOCALE}`);
  }
}

const keyFields = new Set(['titleKey', 'labelKey', 'nameKey', 'descriptionKey', 'messageKey', 'placeholderKey', 'i18nKey']);
const uiFields = new Set([
  'title', 'subTitle', 'headerTitle', 'label', 'description', 'placeholder', 'tooltip', 'help', 'extra',
  'message', 'content', 'okText', 'cancelText', 'confirmText', 'emptyText', 'fallbackMessage', 'aria-label', 'alt',
  'submitText', 'resetText', 'searchText', 'buttonText', 'hint', 'warning', 'errorMessage', 'aria-description',
  'render', 'renderText', 'showTotal', 'optionRender', 'labelRender',
]);
const menuTitles = new Set();
let references = 0;

function checkSource(file, relative, mod, checker) {
  checkSyntax(file, mod);

  function constString(node) {
    const declaration = checker.getSymbolAtLocation(node)?.valueDeclaration;
    if (declaration && ts.isVariableDeclaration(declaration) && (declaration.parent.flags & ts.NodeFlags.Const)) {
      const value = unwrap(declaration.initializer);
      if (value && ts.isStringLiteralLike(value)) return value.text;
    }
  }

  function staticStrings(expression, call) {
    const value = unwrap(expression);
    if (!value) return;
    if (ts.isConditionalExpression(value)) {
      staticStrings(value.whenTrue, call);
      staticStrings(value.whenFalse, call);
    } else if (ts.isStringLiteralLike(value)) {
      checkKey(value.text, value, call);
    } else if (ts.isIdentifier(value)) {
      const key = constString(value);
      if (key !== undefined) checkKey(key, value, call);
    }
  }

  function report(node, text) {
    errors.push(`${location(file, node.getStart())} [module=${mod}] ${text}`);
  }

  function checkKey(key, node, call) {
    references++;
    const entry = catalog.get(key);
    if (!entry) {
      report(node, `Missing translation for key "${key}"`);
    } else if (call && entry.params.length) {
      const args = unwrap(call.arguments[1]);
      // Spread properties and runtime parameter bags cannot be checked statically.
      if (!args || args.text === 'undefined' || (ts.isObjectLiteralExpression(args) && args.properties.every(p => p.name?.text))) {
        const names = new Set(args?.properties?.map(p => p.name.text));
        const missing = entry.params.filter(name => !names.has(name));
        if (missing.length) report(node, `Missing interpolation for "${key}": ${missing.join(', ')}`);
      }
    }
  }

  function visit(node) {
    if (ts.isCallExpression(node)) {
      const callee = node.expression;
      const name = ts.isPropertyAccessExpression(callee) ? callee.name.text : callee.text;
      if (name === 't' || name === 'translate') {
        staticStrings(node.arguments[0], node);
      } else if (name === 'hasTranslation') {
        staticStrings(node.arguments[0]);
      } else if (name === 'push' && callee.expression?.text === 'errorKeys') {
        for (const value of node.arguments) staticStrings(value);
      } else if (name === 'registerBuiltInMenuLabels') {
        collectMenuTitles(node.arguments[0]);
      }
    }
    if (ts.isVariableDeclaration(node) && node.name.text === 'BUILT_IN_MENU_LABELS') {
      collectMenuTitles(node.initializer);
    }
    if (ts.isPropertyAssignment(node) || ts.isJsxAttribute(node)) {
      const name = node.name.text;
      const value = node.initializer;
      if (keyFields.has(name)) {
        staticStrings(value && ts.isJsxExpression(value) ? value.expression : value);
      } else if (node.parent.parent.name?.text === 'jobLabels' && relative.endsWith('/routes.ts')) {
        checkKey(`jobs.label.${name}`, node);
      } else if (node.parent.parent.name?.text?.endsWith('_STATUS_KEYS') ||
                 (name === 'label' && relative === 'features/permissions/utils/menuTreeUtils.ts')) {
        staticStrings(value);
      }
    }

    if (ts.isJsxText(node) || ts.isStringLiteralLike(node) || ts.isTemplateExpression(node)) {
      const text = ts.isTemplateExpression(node)
        ? [node.head.text, ...node.templateSpans.map(s => s.literal.text)].join('...')
        : node.text.trim();
      if (/\p{Script=Han}|[a-z]{2}/iu.test(text) && isUiLiteral(node, text, relative)) {
        report(node, `Hardcoded UI text: ${JSON.stringify(text)}`);
      }
    }
    ts.forEachChild(node, visit);
  }
  visit(file);
}

function collectMenuTitles(object) {
  if (object && ts.isObjectLiteralExpression(object)) {
    for (const prop of object.properties) {
      if (!ts.isPropertyAssignment(prop) || !ts.isObjectLiteralExpression(prop.initializer)) continue;
      const labels = prop.initializer.properties;
      const zh = labels.find(p => p.name?.text === 'zh')?.initializer;
      const en = labels.find(p => p.name?.text === 'en')?.initializer;
      if (zh && en && ts.isStringLiteralLike(zh) && ts.isStringLiteralLike(en)) menuTitles.add(zh.text);
    }
  }
}

function isUiLiteral(node, text, relative) {
  if (ts.isJsxText(node)) return true;
  let parent = node.parent;
  while (ts.isParenthesizedExpression(parent) || ts.isAsExpression(parent) ||
         (ts.isConditionalExpression(parent) && node !== parent.condition) ||
         (ts.isBinaryExpression(parent) && ['+', '||', '??', '&&'].includes(parent.operatorToken.getText())) ||
         (ts.isArrowFunction(parent) && node === parent.body) ||
         ts.isArrayLiteralExpression(parent) || ts.isJsxExpression(parent)) {
    node = parent;
    parent = parent.parent;
  }
  if (ts.isReturnStatement(parent)) {
    const fn = ts.findAncestor(parent, ts.isFunctionLike);
    if (fn && (ts.isArrowFunction(fn) || ts.isFunctionExpression(fn))) {
      node = fn;
      parent = fn.parent;
    }
  }
  if (ts.isJsxElement(parent) || ts.isJsxFragment(parent)) {
    return !(text === 'DST' && relative === 'features/schedules/components/ScheduleEditorDrawer.tsx');
  }
  if (ts.isCallExpression(parent)) {
    const call = parent.expression.getText();
    return /^(?:message|notification|modal)\.(?:success|warning|info|error|loading|confirm)$|^(?:alert|confirm|Promise\.reject)$/.test(call)
      || (call === 'formatApiErrorDescription' && parent.arguments[1] === node);
  }
  if (ts.isNewExpression(parent) && parent.expression.getText() === 'Error') {
    return !ts.isThrowStatement(parent.parent);
  }
  if (!ts.isPropertyAssignment(parent) && !ts.isJsxAttribute(parent)) return false;
  const field = parent.name.text;
  if (!uiFields.has(field) || node !== parent.initializer) return false;
  if (field === 'placeholder' && /^#[\da-f]{6}$/i.test(text)) return false;
  if (ts.isPropertyAssignment(parent)) {
    if (keyFields.has(`${field}Key`) && parent.parent.properties.some(p => p.name?.text === `${field}Key`)) return false;
    if (field === 'message' && relative === 'app/router/featureRoute.ts' &&
        parent.parent.parent.expression?.getText() === 'issues.push') return false;
    if (field === 'title' && menuTitles.has(text) && (relative === 'shared/utils/navigation.ts' ||
        (relative.endsWith('/routes.ts') && parent.parent.parent.expression?.text === 'page'))) return false;
    if (field === 'label' && relative === 'shared/utils/format.ts' && parent.parent.parent.parent.name?.text === 'DATE_FORMAT_OPTIONS') return false;
    if (field === 'label' && relative === 'features/permissions/utils/menuTreeUtils.ts' && text.startsWith('permissions.')) return false;
    if (field === 'title' && text === 'TraceId' && relative === 'features/audit/pages/AuditLogPage.tsx') return false;
  }
  return true;
}

if (scanSource) {
  const paths = globSync('**/*.{ts,tsx}', { cwd: srcDir })
    .map(p => p.replaceAll('\\', '/'))
    .filter(p => !p.startsWith('shared/i18n/locales/') && !/^features\/(assets|expenses)\/locales\//.test(p)
      && !/\.(generated|d)\.tsx?$/.test(p))
    .sort();
  // Resolve local constants with lexical scope, without loading imports, generated schemas or dependencies.
  const program = ts.createProgram(paths.map(p => path.join(srcDir, p)), {
    noResolve: true, noLib: true, types: [], target: ts.ScriptTarget.Latest, moduleDetection: ts.ModuleDetectionKind.Force,
  });
  const checker = program.getTypeChecker();
  const menu = program.getSourceFile(path.join(srcDir, 'shared/i18n/menuDefaults.ts'));
  if (menu) checkSource(menu, 'shared/i18n/menuDefaults.ts', 'shared', checker);
  for (const file of program.getSourceFiles()) {
    if (file === menu) continue;
    const relative = path.relative(srcDir, file.fileName).replaceAll('\\', '/');
    const [area, feature] = relative.split('/');
    const mod = area === 'features' ? feature : area;
    checkSource(file, relative, mod, checker);
  }
}

if (errors.length > 0) {
  console.error(`i18n validation failed with ${errors.length} issue(s):`);
  for (const err of errors) {
    console.error(`  - ${err}`);
  }
  process.exit(1);
}

console.log(
  `[i18n] Verified ${bundles.size} locale module(s) (${catalog.size} keys) with 100% parity between ${BASE_LOCALE} and ${TARGET_LOCALE}.`,
);
if (scanSource) console.log(`[i18n] Checked ${references} static references and UI literals.`);
