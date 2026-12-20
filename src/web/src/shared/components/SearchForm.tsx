import React, { useMemo, useState } from 'react';
import type { FormInstance } from 'antd';
import { DownOutlined, UpOutlined } from '@ant-design/icons';
import { ProCard } from '@ant-design/pro-components/card';
import { QueryFilter } from '@ant-design/pro-components/form';
import { useI18n } from '@/shared/i18n';

export interface SearchFormProps<T extends object> {
  form: FormInstance<T>;
  onSearch: (values: T) => void;
  onReset: () => void;
  primaryFields: React.ReactNode;
  advancedFields?: React.ReactNode;
  defaultExpanded?: boolean;
  loading?: boolean;
}

function flattenFragmentChildren(node: React.ReactNode): React.ReactNode[] {
  const result: React.ReactNode[] = [];
  React.Children.forEach(node, (child) => {
    if (React.isValidElement<{ children?: React.ReactNode }>(child) && child.type === React.Fragment) {
      result.push(...flattenFragmentChildren(child.props.children));
    } else if (child !== null && child !== undefined && child !== false) {
      result.push(child);
    }
  });
  return result;
}

const SEARCH_CARD_STYLES = { body: { padding: '16px 20px 4px' } } as const;

function SearchFormInner<T extends object>({
  form,
  onSearch,
  onReset,
  primaryFields,
  advancedFields,
  defaultExpanded = false,
  loading = false,
}: SearchFormProps<T>) {
  const { t } = useI18n();
  const [collapseState, setCollapseState] = useState(() => ({
    source: defaultExpanded,
    collapsed: !defaultExpanded,
  }));
  const collapsed = collapseState.source === defaultExpanded
    ? collapseState.collapsed
    : !defaultExpanded;
  const handleCollapse = (next: boolean) => {
    setCollapseState({ source: defaultExpanded, collapsed: next });
  };

  const primaryList = flattenFragmentChildren(primaryFields);
  const advancedList = advancedFields ? flattenFragmentChildren(advancedFields) : [];
  const hasAdvanced = advancedList.length > 0;

  const submitter = useMemo(
    () => ({
      submitButtonProps: { loading },
    }),
    [loading],
  );

  return (
    <ProCard className="admin-search-form" styles={SEARCH_CARD_STYLES}>
      <QueryFilter<T>
        form={form}
        labelWidth="auto"
        collapsed={hasAdvanced ? collapsed : false}
        onCollapse={hasAdvanced ? handleCollapse : undefined}
        defaultFormItemsNumber={hasAdvanced ? primaryList.length : primaryList.length + 1}
        searchText={t('common.search')}
        resetText={t('common.reset')}
        collapseRender={
          hasAdvanced
            ? (isCollapsed) => (
                <span>
                  {isCollapsed ? <DownOutlined /> : <UpOutlined />}{' '}
                  {isCollapsed ? t('common.expandFilters') : t('common.collapseFilters')}
                </span>
              )
            : false
        }
        submitter={submitter}
        onFinish={async (values) => {
          onSearch(values);
        }}
        onReset={() => {
          form.resetFields();
          onReset();
        }}
      >
        {primaryList}
        {advancedList}
      </QueryFilter>
    </ProCard>
  );
}

export const SearchForm = React.memo(SearchFormInner) as typeof SearchFormInner;
