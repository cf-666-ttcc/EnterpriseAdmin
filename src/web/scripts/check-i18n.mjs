import { readdir } from 'node:fs/promises';
import path from 'node:path';
import { pathToFileURL } from 'node:url';

const args = process.argv.slice(2);
let localesDir = path.resolve(import.meta.dirname, '../src/shared/i18n/locales');
for (const arg of args) {
  if (arg.startsWith('--locales-dir=')) {
    localesDir = path.resolve(arg.slice('--locales-dir='.length));
  }
}

const BASE_LOCALE = 'zh-CN';
const TARGET_LOCALE = 'en-US';

function extractPlaceholders(text) {
  const found = new Set();
  for (const match of text.matchAll(/\{(\w+)\}/g)) {
    found.add(match[1]);
  }
  return [...found].sort();
}

async function listLocaleModules(locale) {
  const dir = path.join(localesDir, locale);
  const entries = await readdir(dir, { withFileTypes: true });
  return entries
    .filter((entry) => entry.isFile() && entry.name.endsWith('.ts'))
    .map((entry) => entry.name.slice(0, -3))
    .sort();
}

async function loadModuleMessages(locale, moduleName) {
  const filePath = path.join(localesDir, locale, `${moduleName}.ts`);
  const mod = await import(`${pathToFileURL(filePath).href}?t=${Date.now()}`);
  const messages = mod.default;
  if (!messages || typeof messages !== 'object' || Array.isArray(messages)) {
    throw new Error(`[${locale}/${moduleName}] default export must be a Record<string, string>`);
  }
  return messages;
}

const errors = [];
const baseModules = await listLocaleModules(BASE_LOCALE);
const targetModules = await listLocaleModules(TARGET_LOCALE);

const baseSet = new Set(baseModules);
const targetSet = new Set(targetModules);

for (const mod of baseModules) {
  if (!targetSet.has(mod)) {
    errors.push(`[module=${mod}] Missing ${TARGET_LOCALE}/${mod}.ts`);
  }
}
for (const mod of targetModules) {
  if (!baseSet.has(mod)) {
    errors.push(`[module=${mod}] Missing ${BASE_LOCALE}/${mod}.ts`);
  }
}

let totalKeys = 0;
const sharedModules = baseModules.filter((m) => targetSet.has(m));

for (const mod of sharedModules) {
  const baseMessages = await loadModuleMessages(BASE_LOCALE, mod);
  const targetMessages = await loadModuleMessages(TARGET_LOCALE, mod);

  const baseKeys = Object.keys(baseMessages).sort();
  const targetKeys = Object.keys(targetMessages).sort();
  const baseKeySet = new Set(baseKeys);
  const targetKeySet = new Set(targetKeys);
  totalKeys += baseKeys.length;

  for (const key of baseKeys) {
    if (!key.startsWith(`${mod}.`)) {
      errors.push(`[module=${mod}] Key "${key}" in ${BASE_LOCALE} must start with "${mod}."`);
    }
    const baseVal = baseMessages[key];
    if (typeof baseVal !== 'string' || baseVal.trim() === '') {
      errors.push(`[module=${mod}] Empty value for key "${key}" in ${BASE_LOCALE}`);
    }
    if (!targetKeySet.has(key)) {
      errors.push(`[module=${mod}] Missing ${TARGET_LOCALE} translation for key "${key}"`);
      continue;
    }
    const targetVal = targetMessages[key];
    if (typeof targetVal !== 'string' || targetVal.trim() === '') {
      errors.push(`[module=${mod}] Empty value for key "${key}" in ${TARGET_LOCALE}`);
      continue;
    }
    const basePh = extractPlaceholders(baseVal);
    const targetPh = extractPlaceholders(targetVal);
    if (basePh.join(',') !== targetPh.join(',')) {
      errors.push(
        `[module=${mod}] Placeholder mismatch for key "${key}": ${BASE_LOCALE}={${basePh.join(',')}} vs ${TARGET_LOCALE}={${targetPh.join(',')}}`,
      );
    }
  }

  for (const key of targetKeys) {
    if (!key.startsWith(`${mod}.`)) {
      errors.push(`[module=${mod}] Key "${key}" in ${TARGET_LOCALE} must start with "${mod}."`);
    }
    if (!baseKeySet.has(key)) {
      errors.push(`[module=${mod}] Extra ${TARGET_LOCALE} key "${key}" not present in ${BASE_LOCALE}`);
    }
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
  `[i18n] Verified ${sharedModules.length} locale module(s) (${totalKeys} keys) with 100% parity between ${BASE_LOCALE} and ${TARGET_LOCALE}.`,
);
