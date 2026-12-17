import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { mkdirSync, mkdtempDisposableSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import test from 'node:test';

const script = path.join(import.meta.dirname, 'check-i18n.mjs');
const locales = 'shared/i18n/locales';
const core = {
  [`${locales}/zh-CN/modules.ts`]: `export default { 'modules.title': '模块 {name}' };`,
  [`${locales}/en-US/modules.ts`]: `export default { 'modules.title': 'Module {name}' };`,
};

function check(t, files, status, arg = '--src-dir=.') {
  const dir = mkdtempDisposableSync(path.join(tmpdir(), 'web-i18n-'));
  t.after(() => dir.remove());
  for (const [name, text] of Object.entries({ ...core, ...files })) {
    const file = path.join(dir.path, name);
    mkdirSync(path.dirname(file), { recursive: true });
    writeFileSync(file, text);
  }
  const result = spawnSync(process.execPath, [script, arg], { cwd: dir.path, encoding: 'utf8' });
  assert.equal(result.status, status, result.stderr);
  return status === 0 ? result.stdout : result.stderr;
}

test('--locales-dir checks only the supplied copy and reports missing target keys', t => {
  const output = check(t, {
    [`${locales}/en-US/modules.ts`]: 'export default {};',
    'Unrelated.tsx': '<Button>Ignore me</Button>',
  }, 1, `--locales-dir=${locales}`);
  assert.match(output, /zh-CN\/modules.ts:1:\d+ \[module=modules\] Missing en-US translation for key "modules.title"/);
  assert.doesNotMatch(output, /Unrelated/);
});

test('a placeholder mismatch fails independently of source references', t => {
  const output = check(t, {
    [`${locales}/en-US/modules.ts`]: `export default { 'modules.title': 'Module {id}' };`,
  }, 1);
  assert.match(output, /en-US\/modules.ts:1:\d+ \[module=modules\] Placeholder mismatch.*\{name\}.*\{id\}/);
});

test('Framework accepts bilingual defaults, protocols, runtime keys and generated files', t => {
  const output = check(t, {
    'shared/i18n/menuDefaults.ts': `export const BUILT_IN_MENU_LABELS = { home: { zh: '首页', en: 'Home' } };`,
    'features/dashboard/routes.ts': `page('/', 'Home', null, load, { title: '首页' });`,
    'features/dashboard/View.tsx': `
      // t('modules.ignored')
      const header = col === 'currency' || col === '币种';
      const data = { value: '原始值', zh: '中文', en: 'English' };
      const key = 'modules.' + id;
      <Button title={translate('modules.title', { name })}>{t(key)}{data.value}</Button>;
    `,
    'api/openapi.framework.generated.ts': `t('modules.generated')`,
  }, 0);
  assert.match(output, /1 locale module/);
});

test('static keys and known interpolation arguments report source locations', t => {
  const output = check(t, {
    'features/profile/View.tsx': [
      `t('modules.missing');`,
      'translate(`modules.bad`);',
      `const meta = { titleKey: 'modules.unknown' };`,
      `i18n.t('modules.title', { id });`,
      `t(ok ? 'modules.first' : 'modules.second');`,
      `const key = 'modules.local' as const; t(key);`,
      `function dynamic(key: string) { return t(key); }`,
    ].join('\n'),
  }, 1);
  assert.match(output, /View.tsx:1:3 \[module=profile\] Missing translation for key "modules.missing"/);
  for (const key of ['bad', 'unknown', 'first', 'second', 'local']) assert.ok(output.includes(`"modules.${key}"`));
  assert.doesNotMatch(output, /View.tsx:7:/);
  assert.match(output, /View.tsx:4:\d+ .*Missing interpolation for "modules.title": name/);
});

test('UI text, attributes, template fragments, validation and feedback are checked', t => {
  const output = check(t, {
    'features/profile/View.tsx': [
      '<Button aria-label="Save edits">保存</Button>;',
      '<Input placeholder={ok ? `输入${name}` : value} />;',
      `const rules = [{ message: '必填' }];`,
      `message.success('已保存');`,
      `const columns = [{ title: '姓名' }];`,
      `const isHeader = column === '姓名';`,
      'const pagination = { showTotal: total => `共 ${total} 条` };',
      `const status = { render: () => { return '已完成'; } };`,
    ].join('\n'),
  }, 1);
  assert.match(output, /8 issue\(s\)/);
  assert.match(output, /View.tsx:1:\d+ \[module=profile\] Hardcoded UI text/);
  for (const text of ['Save edits', '保存', '输入...', '必填', '已保存', '姓名', '共 ... 条', '已完成']) {
    assert.ok(output.includes(`"${text}"`), text);
  }
});

test('only mapped route titles are excluded and other UI in the same file is checked', t => {
  const output = check(t, {
    'features/dashboard/routes.ts': `
      registerBuiltInMenuLabels({ home: { zh: '首页', en: 'Home' } });
      page('/', 'Home', null, load, { title: '首页' });
      page('/other', 'Other', null, load, { title: '缺少翻译' });
      message.error('首页');`,
  }, 1);
  assert.match(output, /2 issue\(s\)/);
  assert.match(output, /routes.ts:4:\d+ .*Hardcoded UI text: "缺少翻译"/);
  assert.match(output, /routes.ts:5:\d+ .*Hardcoded UI text: "首页"/);
});

test('Full loads both local catalogs with owner-specific exceptions', t => {
  const files = {};
  for (const [mod, keys] of Object.entries({
    assets: ['assets.title', 'modules.name.assets', 'errors.ASSET_404'],
    expenses: ['expenses.title', 'modules.name.expenses', 'errors.EXPENSE_404',
      'jobs.label.ExpenseImport', 'jobs.label.ExpenseExport', 'notifications.expense.approved'],
  })) {
    for (const locale of ['zh-CN', 'en-US']) {
      const catalog = Object.fromEntries(keys.map(key => [key, locale === 'zh-CN' ? '示例' : 'Example']));
      files[`features/${mod}/locales/${locale}.ts`] = `const messages = ${JSON.stringify(catalog)} satisfies Record<string, string>; export default messages;`;
    }
    files[`features/${mod}/routes.ts`] = `registerBuiltInMenuLabels({ home: { zh: '菜单', en: 'Menu' } });
      const route = { title: '菜单', titleKey: '${mod}.title' };`;
  }
  assert.match(check(t, files, 0), /3 locale module\(s\) \(10 keys\)/);
});

test('example bundles reject foreign keys, duplicates and unpaired translations', t => {
  const output = check(t, {
    'features/assets/locales/zh-CN.ts': `export default { 'assets.ok': '好', 'assets.ok': '好', 'errors.EXPENSE_BAD': '坏' };`,
    'features/assets/locales/en-US.ts': `export default { 'assets.extra': 'Extra' };`,
    'features/expenses/locales/zh-CN.ts': `export default { 'jobs.label.ExpenseImportOther': '错' };`,
  }, 1);
  assert.match(output, /\[module=assets\] Duplicate key "assets.ok"/);
  assert.match(output, /\[module=assets\] Key "errors.EXPENSE_BAD"/);
  assert.match(output, /Missing en-US translation for key "assets.ok"/);
  assert.match(output, /Extra en-US key "assets.extra"/);
  assert.match(output, /\[module=expenses\] Key "jobs.label.ExpenseImportOther"/);
  assert.match(output, /\[module=expenses\] Missing en-US.ts/);
});
