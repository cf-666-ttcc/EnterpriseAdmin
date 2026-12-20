import React, { useMemo } from 'react';
import { Select, Tag } from 'antd';
import { useQuery } from '@tanstack/react-query';
import { openapiClient, unwrapOpenApi } from '@/api/openapiClient';
import { dictionariesKeys } from '@/api/queryKeys';
import { useI18n } from '@/shared/i18n';

interface DictionaryItemOption {
  value: string;
  label: string;
  isActive: boolean;
}

interface DictionaryTypeGroup {
  code: string;
  items: DictionaryItemOption[];
}

interface IndexedDictionaryGroup {
  items: DictionaryItemOption[];
  byValue: Map<string, DictionaryItemOption>;
}

const EMPTY_GROUP: IndexedDictionaryGroup = {
  items: [],
  byValue: new Map(),
};

const dictionaryIndexCache = new WeakMap<
  DictionaryTypeGroup[],
  Map<string, IndexedDictionaryGroup>
>();

function getIndexedDictionaries(
  groups: DictionaryTypeGroup[] | undefined,
): Map<string, IndexedDictionaryGroup> | undefined {
  if (!groups) return undefined;
  const cached = dictionaryIndexCache.get(groups);
  if (cached) return cached;
  const map = new Map<string, IndexedDictionaryGroup>();
  for (const group of groups) {
    const byValue = new Map<string, DictionaryItemOption>();
    for (const item of group.items) {
      byValue.set(item.value, item);
    }
    map.set(group.code, { items: group.items, byValue });
  }
  dictionaryIndexCache.set(groups, map);
  return map;
}

function useDictionaryGroup(typeCode: string) {
  const query = useQuery({
    queryKey: dictionariesKeys.all,
    queryFn: ({ signal }) =>
      unwrapOpenApi<DictionaryTypeGroup[]>(
        openapiClient.GET('/api/v1/dictionaries', { signal }),
        'GET',
      ),
    staleTime: 60_000,
    select: (data) => getIndexedDictionaries(data)?.get(typeCode) ?? EMPTY_GROUP,
  });

  const group = query.data ?? EMPTY_GROUP;
  return { items: group.items, byValue: group.byValue, isLoading: query.isLoading };
}

export interface DictSelectProps {
  typeCode: string;
  value?: string | null;
  onChange?: (value: string | undefined) => void;
  placeholder?: string;
  allowClear?: boolean;
  disabled?: boolean;
  style?: React.CSSProperties;
}

export const DictSelect: React.FC<DictSelectProps> = React.memo(({
  typeCode,
  value,
  onChange,
  placeholder,
  allowClear = true,
  disabled = false,
  style,
}) => {
  const { t } = useI18n();
  const { items, isLoading } = useDictionaryGroup(typeCode);
  const disabledSuffix = t('common.disabledSuffix');

  const options = useMemo(
    () =>
      items
        .filter((item) => item.isActive || item.value === value)
        .map((item) => ({
          value: item.value,
          label: item.isActive ? item.label : `${item.label} ${disabledSuffix}`,
          disabled: !item.isActive,
        })),
    [disabledSuffix, items, value],
  );

  return (
    <Select
      value={value ?? undefined}
      onChange={(next) => onChange?.(next ?? undefined)}
      options={options}
      loading={isLoading}
      allowClear={allowClear}
      disabled={disabled}
      placeholder={placeholder ?? t('common.pleaseSelect')}
      style={style}
    />
  );
});

export interface DictTagProps {
  typeCode: string;
  value?: string | null;
  fallbackLabel?: string | null;
}

export const DictTag: React.FC<DictTagProps> = React.memo(({ typeCode, value, fallbackLabel }) => {
  const { t } = useI18n();
  const { byValue } = useDictionaryGroup(typeCode);
  if (!value) return <span>-</span>;
  const matched = byValue.get(value);
  if (!matched) return <Tag>{fallbackLabel || value}</Tag>;
  return (
    <Tag color={matched.isActive ? 'blue' : 'default'}>
      {matched.isActive ? matched.label : `${matched.label} ${t('common.disabledParen')}`}
    </Tag>
  );
});
