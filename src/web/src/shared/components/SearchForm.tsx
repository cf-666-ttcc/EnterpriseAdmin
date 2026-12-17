import React, { useState } from 'react';
import { Button, Card, Form, Space, type FormInstance } from 'antd';
import { DownOutlined, ReloadOutlined, SearchOutlined, UpOutlined } from '@ant-design/icons';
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

export function SearchForm<T extends object>({
  form,
  onSearch,
  onReset,
  primaryFields,
  advancedFields,
  defaultExpanded = false,
  loading = false,
}: SearchFormProps<T>) {
  const { t } = useI18n();
  const [expanded, setExpanded] = useState(defaultExpanded);
  const [prevDefaultExpanded, setPrevDefaultExpanded] = useState(defaultExpanded);

  if (defaultExpanded !== prevDefaultExpanded) {
    setPrevDefaultExpanded(defaultExpanded);
    if (defaultExpanded) {
      setExpanded(true);
    }
  }

  return (
    <Card styles={{ body: { padding: '16px 20px 4px' } }}>
      <Form<T>
        form={form}
        layout="inline"
        onFinish={onSearch}
        style={{ rowGap: 12, alignItems: 'flex-start' }}
      >
        {primaryFields}
        {advancedFields && (
          <div style={{ display: expanded ? 'contents' : 'none' }} aria-hidden={!expanded}>
            {advancedFields}
          </div>
        )}
        <Form.Item style={{ marginBottom: 12 }}>
          <Space size={8}>
            <Button type="primary" htmlType="submit" icon={<SearchOutlined />} loading={loading}>
              {t('common.search')}
            </Button>
            <Button
              icon={<ReloadOutlined />}
              onClick={() => {
                form.resetFields();
                onReset();
              }}
            >
              {t('common.reset')}
            </Button>
            {advancedFields && (
              <Button
                type="link"
                style={{ paddingInline: 4 }}
                onClick={() => setExpanded((prev) => !prev)}
                icon={expanded ? <UpOutlined /> : <DownOutlined />}
              >
                {expanded ? t('common.collapseFilters') : t('common.expandFilters')}
              </Button>
            )}
          </Space>
        </Form.Item>
      </Form>
    </Card>
  );
}
