import React, { useMemo } from 'react';
import { Select, Tag } from 'antd';
import { useQuery } from '@tanstack/react-query';
import { apiRequest } from '@/api/client';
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

function useDictionaryItems(typeCode: string) {
  const query = useQuery({
    queryKey: ['dictionaries'] as const,
    queryFn: ({ signal }) => apiRequest<DictionaryTypeGroup[]>('/api/v1/dictionaries', { signal }),
    staleTime: 60_000,
  });

  const items = useMemo(() => {
    const found = (query.data ?? []).find((t) => t.code === typeCode);
    return found?.items ?? [];
  }, [query.data, typeCode]);

  return { items, isLoading: query.isLoading };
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

export const DictSelect: React.FC<DictSelectProps> = ({
  typeCode,
  value,
  onChange,
  placeholder,
  allowClear = true,
  disabled = false,
  style,
}) => {
  const { t } = useI18n();
  const { items, isLoading } = useDictionaryItems(typeCode);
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
};

export interface DictTagProps {
  typeCode: string;
  value?: string | null;
  fallbackLabel?: string | null;
}

export const DictTag: React.FC<DictTagProps> = ({ typeCode, value, fallbackLabel }) => {
  const { t } = useI18n();
  const { items } = useDictionaryItems(typeCode);
  if (!value) return <span>-</span>;
  const matched = items.find((i) => i.value === value);
  if (!matched) return <Tag>{fallbackLabel || value}</Tag>;
  return (
    <Tag color={matched.isActive ? 'blue' : 'default'}>
      {matched.isActive ? matched.label : `${matched.label} ${t('common.disabledParen')}`}
    </Tag>
  );
};
