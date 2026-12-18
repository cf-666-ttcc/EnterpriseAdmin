import { afterEach, describe, expect, it, vi } from 'vitest';
import {
  getActiveLocale,
  hasTranslation,
  registerFeatureMessages,
  setActiveLocale,
  translate,
  translateFieldMessage,
} from '@/shared/i18n';

describe('shared/i18n (i18next)', () => {
  afterEach(() => {
    setActiveLocale('zh-CN');
  });

  it('translates flat keys synchronously in both zh-CN and en-US', () => {
    setActiveLocale('zh-CN');
    expect(getActiveLocale()).toBe('zh-CN');
    expect(translate('common.search')).toBe('查询');

    setActiveLocale('en-US');
    expect(getActiveLocale()).toBe('en-US');
    expect(translate('common.search')).toBe('Search');
  });

  it('interpolates single-brace placeholders including {count} without triggering pluralization', () => {
    expect(translate('common.tableSelectedCount', { count: 3 }, 'zh-CN')).toContain('3');
    expect(translate('common.tableSelectedCount', { count: 1 }, 'en-US')).toContain('1');
    expect(translate('common.tableSelectedCount', { count: 0 }, 'en-US')).toContain('0');
    expect(translate('common.tableTotal', { total: 42 }, 'en-US')).toContain('42');
  });

  it('checks exact-locale key existence without falling back to zh-CN', () => {
    registerFeatureMessages(
      { 'test.onlyZhKey': '仅中文' },
      {},
    );

    setActiveLocale('zh-CN');
    expect(hasTranslation('test.onlyZhKey')).toBe(true);

    setActiveLocale('en-US');
    expect(hasTranslation('test.onlyZhKey')).toBe(false);

    // Translating a missing en-US key warns once and falls back to zh-CN value
    const warnSpy = vi.spyOn(console, 'warn').mockImplementation(() => {});
    try {
      expect(translate('test.onlyZhKey')).toBe('仅中文');
      expect(warnSpy).toHaveBeenCalledTimes(1);
    } finally {
      warnSpy.mockRestore();
    }
  });

  it('indexes and translates errors.field.* messages across locales', () => {
    registerFeatureMessages(
      { 'errors.field.testSample': '字段不能为空' },
      { 'errors.field.testSample': 'Field is required' },
    );

    setActiveLocale('en-US');
    expect(translateFieldMessage('字段不能为空')).toBe('Field is required');
    expect(translateFieldMessage('unmapped raw message')).toBe('unmapped raw message');
  });
});
