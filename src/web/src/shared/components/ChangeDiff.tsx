import React from 'react';
import { Empty, Table, Tag, Typography, type TableColumnsType } from 'antd';
import { useI18n } from '@/shared/i18n';

export interface ChangeDiffItem {
  key: string;
  label?: string;
  before: string | number | boolean | null | undefined;
  after: string | number | boolean | null | undefined;
}

export interface ChangeDiffProps {
  items: readonly ChangeDiffItem[];
  emptyText?: string;
  compact?: boolean;
  'data-testid'?: string;
}

function formatDiffValue(
  value: ChangeDiffItem['before'],
  emptyLabel: string,
  yesLabel: string,
  noLabel: string,
): { text: string; isEmpty: boolean } {
  if (value === null || value === undefined || value === '') {
    return { text: emptyLabel, isEmpty: true };
  }
  if (typeof value === 'boolean') {
    return { text: value ? yesLabel : noLabel, isEmpty: false };
  }
  return { text: String(value), isEmpty: false };
}

export const ChangeDiff: React.FC<ChangeDiffProps> = ({
  items,
  emptyText,
  compact = true,
  'data-testid': testId,
}) => {
  const { t } = useI18n();
  const emptyMarker = t('common.diffEmpty');
  const yesLabel = t('common.yes');
  const noLabel = t('common.no');

  const columns: TableColumnsType<ChangeDiffItem> = [
    {
      title: t('common.diffField'),
      dataIndex: 'label',
      key: 'field',
      width: 180,
      render: (_: unknown, row) => (
        <Typography.Text strong>{row.label || row.key}</Typography.Text>
      ),
    },
    {
      title: t('common.diffBefore'),
      dataIndex: 'before',
      key: 'before',
      render: (val: ChangeDiffItem['before']) => {
        const formatted = formatDiffValue(val, emptyMarker, yesLabel, noLabel);
        return (
          <Typography.Text
            delete={!formatted.isEmpty}
            type="secondary"
            style={{ wordBreak: 'break-all' }}
          >
            {formatted.text}
          </Typography.Text>
        );
      },
    },
    {
      title: t('common.diffAfter'),
      dataIndex: 'after',
      key: 'after',
      render: (val: ChangeDiffItem['after']) => {
        const formatted = formatDiffValue(val, emptyMarker, yesLabel, noLabel);
        return (
          <Typography.Text
            strong={!formatted.isEmpty}
            type={formatted.isEmpty ? 'secondary' : 'success'}
            style={{ wordBreak: 'break-all' }}
          >
            {formatted.text}
          </Typography.Text>
        );
      },
    },
    {
      title: t('common.diffChange'),
      key: 'kind',
      width: 96,
      render: (_: unknown, row) => {
        const beforeEmpty = row.before === null || row.before === undefined || row.before === '';
        const afterEmpty = row.after === null || row.after === undefined || row.after === '';
        if (beforeEmpty && !afterEmpty) {
          return <Tag color="green">{t('common.diffAdded')}</Tag>;
        }
        if (!beforeEmpty && afterEmpty) {
          return <Tag color="orange">{t('common.diffCleared')}</Tag>;
        }
        return <Tag color="blue">{t('common.diffModified')}</Tag>;
      },
    },
  ];

  if (items.length === 0) {
    return (
      <Empty
        data-testid={testId}
        image={Empty.PRESENTED_IMAGE_SIMPLE}
        description={emptyText ?? t('common.diffNoChanges')}
      />
    );
  }

  return (
    <Table<ChangeDiffItem>
      data-testid={testId}
      rowKey="key"
      size={compact ? 'small' : 'middle'}
      pagination={false}
      scroll={{ x: 520 }}
      columns={columns}
      dataSource={[...items]}
    />
  );
};
