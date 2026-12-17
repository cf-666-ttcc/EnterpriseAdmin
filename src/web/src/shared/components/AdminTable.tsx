import React, { useMemo } from 'react';
import {
  Alert,
  Button,
  Card,
  Checkbox,
  Divider,
  Dropdown,
  Empty,
  Popover,
  Space,
  Table,
  Tooltip,
  Typography,
  type MenuProps,
  type TableColumnsType,
} from 'antd';
import {
  ArrowDownOutlined,
  ArrowUpOutlined,
  ColumnHeightOutlined,
  ReloadOutlined,
  SettingOutlined,
} from '@ant-design/icons';
import { useUserPreferences } from '@/app/UserPreferencesContext';
import { useLayoutSettings } from '@/app/LayoutSettingsContext';
import { formatApiErrorDescription } from '@/shared/formErrors';
import { useI18n } from '@/shared/i18n';

export interface AdminTableSelection {
  selectedRowKeys: React.Key[];
  onChange: (keys: React.Key[]) => void;
}

export interface AdminTableProps<T extends object> {
  tableKey: string;
  rowKey: keyof T | ((record: T) => React.Key);
  columns: TableColumnsType<T>;
  dataSource: T[];
  loading?: boolean;
  error?: unknown;
  onRetry?: () => void;
  total: number;
  page: number;
  pageSize: number;
  onPageChange: (page: number, pageSize: number) => void;
  onRefresh?: () => void;
  title?: React.ReactNode;
  toolbarExtra?: React.ReactNode;
  selection?: AdminTableSelection;
  emptyDescription?: string;
  scrollX?: number | string;
}

function getColumnKey<T>(col: TableColumnsType<T>[number], index: number): string {
  if (col.key !== undefined && col.key !== null) return String(col.key);
  if ('dataIndex' in col && col.dataIndex !== undefined && col.dataIndex !== null) {
    return Array.isArray(col.dataIndex) ? col.dataIndex.join('.') : String(col.dataIndex);
  }
  return `col_${index}`;
}

export function AdminTable<T extends object>({
  tableKey,
  rowKey,
  columns,
  dataSource,
  loading = false,
  error,
  onRetry,
  total,
  page,
  pageSize,
  onPageChange,
  onRefresh,
  title,
  toolbarExtra,
  selection,
  emptyDescription,
  scrollX = 'max-content',
}: AdminTableProps<T>) {
  const { t } = useI18n();
  const { getTablePreference, saveTablePreference } = useUserPreferences();
  const { settings } = useLayoutSettings();
  const tablePref = getTablePreference(tableKey);
  const density = tablePref.density ?? settings.tableDensity ?? 'middle';
  const resolvedEmptyDescription = emptyDescription ?? t('common.tableEmpty');
  const hiddenSet = useMemo(
    () => new Set(tablePref.hiddenColumns ?? []),
    [tablePref.hiddenColumns],
  );

  const columnMeta = useMemo(() => {
    const base = columns.map((col, idx) => ({
      key: getColumnKey(col, idx),
      label: typeof col.title === 'string' ? col.title : getColumnKey(col, idx),
      column: col,
    }));
    const savedOrder = tablePref.columnOrder;
    if (!savedOrder || savedOrder.length === 0) return base;
    const rank = new Map<string, number>();
    savedOrder.forEach((key, idx) => {
      if (!rank.has(key)) rank.set(key, idx);
    });
    return [...base].sort((a, b) => {
      const ra = rank.get(a.key);
      const rb = rank.get(b.key);
      if (ra !== undefined && rb !== undefined) return ra - rb;
      if (ra !== undefined) return -1;
      if (rb !== undefined) return 1;
      return 0;
    });
  }, [columns, tablePref.columnOrder]);

  // Only count hidden keys that exist in the current column set so stale saved keys never block hiding valid columns
  const activeHiddenSet = useMemo(() => {
    const validKeys = new Set(columnMeta.map((m) => m.key));
    const filtered = new Set<string>();
    for (const key of hiddenSet) {
      if (validKeys.has(key)) filtered.add(key);
    }
    return filtered;
  }, [columnMeta, hiddenSet]);

  const visibleColumns = useMemo(
    () => columnMeta.filter((m) => !activeHiddenSet.has(m.key)).map((m) => m.column),
    [activeHiddenSet, columnMeta],
  );

  const toggleColumn = (colKey: string, visible: boolean) => {
    const nextHidden = new Set(activeHiddenSet);
    if (visible) {
      nextHidden.delete(colKey);
    } else {
      // Keep at least one column visible
      if (columnMeta.length - nextHidden.size <= 1) return;
      nextHidden.add(colKey);
    }
    saveTablePreference(tableKey, {
      ...tablePref,
      hiddenColumns: [...nextHidden],
    });
  };

  const getFixedGroup = (col: TableColumnsType<T>[number]): 'left' | 'none' | 'right' => {
    if (col.fixed === 'left' || col.fixed === true) return 'left';
    if (col.fixed === 'right') return 'right';
    return 'none';
  };

  const moveColumn = (index: number, delta: -1 | 1) => {
    const targetIndex = index + delta;
    if (targetIndex < 0 || targetIndex >= columnMeta.length) return;
    if (getFixedGroup(columnMeta[index]!.column) !== getFixedGroup(columnMeta[targetIndex]!.column)) {
      return;
    }
    const nextOrder = columnMeta.map((m) => m.key);
    const [moved] = nextOrder.splice(index, 1);
    nextOrder.splice(targetIndex, 0, moved!);
    saveTablePreference(tableKey, {
      ...tablePref,
      columnOrder: nextOrder,
    });
  };

  const densityMenuItems: MenuProps['items'] = [
    { key: 'large', label: t('common.tableDensityLarge') },
    { key: 'middle', label: t('common.tableDensityMiddle') },
    { key: 'small', label: t('common.tableDensitySmall') },
  ];

  const visibleCount = columnMeta.length - activeHiddenSet.size;
  const columnSettingContent = (
    <div style={{ minWidth: 210 }}>
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: 8 }}>
        <Typography.Text strong>{t('common.tableColumnsDisplay')}</Typography.Text>
        <Button
          type="link"
          size="small"
          style={{ padding: 0 }}
          onClick={() => saveTablePreference(tableKey, null)}
        >
          {t('common.reset')}
        </Button>
      </div>
      <Divider style={{ margin: '6px 0' }} />
      <Space orientation="vertical" size={6} style={{ width: '100%' }}>
        {columnMeta.map((m, idx) => {
          const checked = !activeHiddenSet.has(m.key);
          const lockLast = checked && visibleCount <= 1;
          const group = getFixedGroup(m.column);
          const canMoveUp = idx > 0 && getFixedGroup(columnMeta[idx - 1]!.column) === group;
          const canMoveDown = idx < columnMeta.length - 1 && getFixedGroup(columnMeta[idx + 1]!.column) === group;
          return (
            <div
              key={m.key}
              style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 8 }}
            >
              <Checkbox
                checked={checked}
                disabled={lockLast}
                onChange={(e) => toggleColumn(m.key, e.target.checked)}
              >
                {m.label}
              </Checkbox>
              <Space size={2}>
                <Button
                  type="text"
                  size="small"
                  aria-label={t('common.tableMoveUp', { label: m.label })}
                  icon={<ArrowUpOutlined />}
                  disabled={!canMoveUp}
                  onClick={() => moveColumn(idx, -1)}
                />
                <Button
                  type="text"
                  size="small"
                  aria-label={t('common.tableMoveDown', { label: m.label })}
                  icon={<ArrowDownOutlined />}
                  disabled={!canMoveDown}
                  onClick={() => moveColumn(idx, 1)}
                />
              </Space>
            </div>
          );
        })}
      </Space>
    </div>
  );

  return (
    <Card
      styles={{ body: { padding: 16 } }}
      data-table-key={tableKey}
    >
      <div
        style={{
          display: 'flex',
          justifyContent: 'space-between',
          alignItems: 'center',
          flexWrap: 'wrap',
          gap: 12,
          marginBottom: 12,
        }}
      >
        <div>
          {typeof title === 'string' ? (
            <Typography.Text strong style={{ fontSize: 15 }}>
              {title}
            </Typography.Text>
          ) : (
            title
          )}
        </div>
        <Space wrap size={8}>
          {toolbarExtra}
          {onRefresh && (
            <Tooltip title={t('common.refresh')}>
              <Button
                aria-label={t('common.tableRefreshLabel')}
                icon={<ReloadOutlined />}
                loading={loading}
                onClick={onRefresh}
              />
            </Tooltip>
          )}
          <Dropdown
            trigger={['click']}
            menu={{
              items: densityMenuItems,
              selectedKeys: [density],
              onClick: ({ key }) => {
                if (key === 'large' || key === 'middle' || key === 'small') {
                  saveTablePreference(tableKey, { ...tablePref, density: key });
                }
              },
            }}
          >
            <Tooltip title={t('common.tableDensity')}>
              <Button aria-label={t('common.tableDensityLabel')} icon={<ColumnHeightOutlined />} />
            </Tooltip>
          </Dropdown>
          <Popover
            trigger="click"
            placement="bottomRight"
            content={columnSettingContent}
          >
            <Tooltip title={t('common.tableColumns')}>
              <Button aria-label={t('common.tableColumns')} icon={<SettingOutlined />} />
            </Tooltip>
          </Popover>
        </Space>
      </div>

      {selection && selection.selectedRowKeys.length > 0 && (
        <Alert
          type="info"
          showIcon
          style={{ marginBottom: 12 }}
          title={t('common.tableSelectedCount', { count: selection.selectedRowKeys.length })}
          action={
            <Button size="small" type="link" onClick={() => selection.onChange([])}>
              {t('common.tableClearSelection')}
            </Button>
          }
        />
      )}

      {error ? (
        <Alert
          type="error"
          showIcon
          title={t('common.tableLoadError')}
          description={formatApiErrorDescription(error, t('common.tableLoadErrorDesc'))}
          action={
            onRetry && (
              <Button size="small" onClick={onRetry}>
                {t('common.retry')}
              </Button>
            )
          }
        />
      ) : (
        <Table<T>
          rowKey={rowKey}
          size={density}
          columns={visibleColumns}
          dataSource={dataSource}
          loading={loading}
          scroll={{ x: scrollX }}
          rowSelection={
            selection
              ? {
                  selectedRowKeys: selection.selectedRowKeys,
                  onChange: (keys) => selection.onChange(keys),
                }
              : undefined
          }
          locale={{
            emptyText: <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description={resolvedEmptyDescription} />,
          }}
          pagination={{
            current: page,
            pageSize,
            total,
            showSizeChanger: true,
            pageSizeOptions: [10, 20, 50, 100],
            showTotal: (tot) => t('common.tableTotal', { total: tot }),
            onChange: onPageChange,
          }}
        />
      )}
    </Card>
  );
}
