import React, { useCallback, useMemo, useState } from 'react';
import {
  Button,
  Checkbox,
  Divider,
  Dropdown,
  Empty,
  InputNumber,
  Popover,
  Space,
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
import { ProTable, type ProColumns } from '@ant-design/pro-components/table';
import { arrayMove } from '@dnd-kit/sortable';
import {
  clampColumnWidth,
  getTableColumnKey,
  MAX_COLUMN_WIDTH,
  MIN_COLUMN_WIDTH,
  useResizableColumns,
} from '@/shared/hooks/useResizableColumns';
import { SortableList } from '@/shared/components/SortableList';
import { useUserPreferences } from '@/app/providers/UserPreferencesContext';
import { useLayoutSettings } from '@/app/providers/LayoutSettingsContext';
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

function resolveDataIndexValue<T extends object>(record: T, dataIndex: unknown): unknown {
  if (dataIndex === undefined || dataIndex === null) return record;
  if (Array.isArray(dataIndex)) {
    let cur: unknown = record;
    for (const part of dataIndex) {
      if (cur === null || cur === undefined || typeof cur !== 'object') return undefined;
      cur = (cur as Record<string, unknown>)[String(part)];
    }
    return cur;
  }
  return (record as Record<string, unknown>)[String(dataIndex)];
}

const CARD_PROPS = { styles: { body: { padding: 16 } } } as const;
const PAGE_SIZE_OPTIONS = [10, 20, 50, 100];

function getFixedGroup<T>(col: TableColumnsType<T>[number]): 'left' | 'none' | 'right' {
  if (col.fixed === 'left' || col.fixed === true) return 'left';
  if (col.fixed === 'right') return 'right';
  return 'none';
}

interface ColumnMetaItem<T extends object> {
  key: string;
  label: string;
  column: TableColumnsType<T>[number];
}

interface ColumnWidthInputProps {
  colKey: string;
  label: string;
  committedValue?: number;
  defaultWidth?: number;
  onCommit: (width: number) => void;
  onReset: () => void;
}

const ColumnWidthInput: React.FC<ColumnWidthInputProps> = ({
  colKey,
  label,
  committedValue,
  defaultWidth,
  onCommit,
  onReset,
}) => {
  const { t } = useI18n();
  const displayWidth = committedValue ?? defaultWidth ?? null;
  const [prevProp, setPrevProp] = useState<number | null>(displayWidth);
  const [draft, setDraft] = useState<number | null>(displayWidth);

  if (displayWidth !== prevProp) {
    setPrevProp(displayWidth);
    setDraft(displayWidth);
  }

  const commitDraft = (val: number | null) => {
    if (val === null || val === undefined) {
      if (committedValue !== undefined) {
        onReset();
      } else {
        setDraft(defaultWidth ?? null);
      }
      return;
    }
    const clamped = clampColumnWidth(val);
    setDraft(clamped);
    if (clamped !== displayWidth || committedValue !== undefined) {
      onCommit(clamped);
    }
  };

  return (
    <InputNumber
      size="small"
      min={MIN_COLUMN_WIDTH}
      max={MAX_COLUMN_WIDTH}
      step={10}
      precision={0}
      value={draft}
      placeholder={t('common.tableColumnWidthAuto')}
      suffix={t('common.tableColumnWidthUnit')}
      aria-label={t('common.tableColumnWidthLabel', { label })}
      data-testid={`col-width-input-${colKey}`}
      style={{ width: 88 }}
      onChange={(next) => {
        setDraft(next);
        if (next === null && committedValue !== undefined) {
          onReset();
        }
      }}
      onStep={(next) => commitDraft(next)}
      onBlur={() => commitDraft(draft)}
      onPressEnter={() => commitDraft(draft)}
    />
  );
};

interface ColumnSettingsPanelProps<T extends object> {
  tableKey: string;
  tablePref: ReturnType<ReturnType<typeof useUserPreferences>['getTablePreference']>;
  columnMeta: readonly ColumnMetaItem<T>[];
  activeHiddenSet: ReadonlySet<string>;
  columnWidths: Record<string, number>;
  onSetColumnWidth: (colKey: string, width: number) => void;
  onResetColumnWidth: (colKey: string) => void;
  saveTablePreference: ReturnType<typeof useUserPreferences>['saveTablePreference'];
}

function ColumnSettingsPanel<T extends object>({
  tableKey,
  tablePref,
  columnMeta,
  activeHiddenSet,
  columnWidths,
  onSetColumnWidth,
  onResetColumnWidth,
  saveTablePreference,
}: ColumnSettingsPanelProps<T>) {
  const { t } = useI18n();
  const visibleCount = columnMeta.length - activeHiddenSet.size;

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

  const canReorderColumns = (activeKey: string, overKey: string) => {
    const activeMeta = columnMeta.find((m) => m.key === activeKey);
    const overMeta = columnMeta.find((m) => m.key === overKey);
    if (!activeMeta || !overMeta) return false;
    return getFixedGroup(activeMeta.column) === getFixedGroup(overMeta.column);
  };

  const reorderColumns = (activeKey: string, overKey: string) => {
    if (!canReorderColumns(activeKey, overKey)) return;
    const keys = columnMeta.map((m) => m.key);
    const oldIndex = keys.indexOf(activeKey);
    const newIndex = keys.indexOf(overKey);
    if (oldIndex < 0 || newIndex < 0 || oldIndex === newIndex) return;
    saveTablePreference(tableKey, {
      ...tablePref,
      columnOrder: arrayMove(keys, oldIndex, newIndex),
    });
  };

  return (
    <div style={{ minWidth: 280 }}>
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
      <SortableList
        items={columnMeta}
        getId={(m) => m.key}
        getDragLabel={(m) => t('common.dragToReorder', { label: m.label })}
        canReorder={canReorderColumns}
        onReorder={reorderColumns}
        gap={6}
        renderRow={(m, idx, dragHandle) => {
          const checked = !activeHiddenSet.has(m.key);
          const lockLast = checked && visibleCount <= 1;
          const group = getFixedGroup(m.column);
          const canMoveUp = idx > 0 && getFixedGroup(columnMeta[idx - 1]!.column) === group;
          const canMoveDown = idx < columnMeta.length - 1 && getFixedGroup(columnMeta[idx + 1]!.column) === group;
          const defaultWidth = typeof m.column.width === 'number' ? m.column.width : undefined;
          return (
            <div
              style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 8 }}
            >
              <Space size={4} align="center">
                {dragHandle}
                <Checkbox
                  checked={checked}
                  disabled={lockLast}
                  onChange={(e) => toggleColumn(m.key, e.target.checked)}
                >
                  {m.label}
                </Checkbox>
              </Space>
              <Space size={2} align="center">
                <ColumnWidthInput
                  colKey={m.key}
                  label={m.label}
                  committedValue={columnWidths[m.key]}
                  defaultWidth={defaultWidth}
                  onCommit={(width) => onSetColumnWidth(m.key, width)}
                  onReset={() => onResetColumnWidth(m.key)}
                />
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
        }}
      />
    </div>
  );
}

function AdminTableInner<T extends object>({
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
      key: getTableColumnKey(col, idx),
      label: typeof col.title === 'string' ? col.title : getTableColumnKey(col, idx),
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

  // Apply server-persisted column order & visibility before passing to ProTable.
  // 1) Avoid ProTable's controlled columnsState because @ant-design/pro-components 3.1.16-2
  //    invokes columnsState.onChange inside its internal useEffect([columnsState.value]),
  //    which would loop with saveTablePreference and drop column.fixed metadata.
  // 2) Adapt Ant Design Table's render(value, record, index) signature so callers receive
  //    raw field values (booleans, arrays, nulls) instead of ProTable's pre-rendered DOM node.
  const visibleProColumns = useMemo<ProColumns<T>[]>(
    () =>
      columnMeta
        .filter((meta) => !activeHiddenSet.has(meta.key))
        .map((meta) => {
          const col = meta.column;
          const antdRender = 'render' in col ? col.render : undefined;
          const dataIndex = 'dataIndex' in col ? col.dataIndex : undefined;
          return {
            ...(col as ProColumns<T>),
            key: meta.key,
            render: antdRender
              ? (_dom, record, index) =>
                  antdRender(resolveDataIndexValue(record, dataIndex), record, index) as React.ReactNode
              : undefined,
          };
        }),
    [activeHiddenSet, columnMeta],
  );

  const {
    columns: resizableColumns,
    components: tableComponents,
    committedWidths,
    setColumnWidth,
    resetColumnWidth,
  } = useResizableColumns(visibleProColumns, { tableKey });

  const densityMenuItems = useMemo<MenuProps['items']>(
    () => [
      { key: 'large', label: t('common.tableDensityLarge') },
      { key: 'middle', label: t('common.tableDensityMiddle') },
      { key: 'small', label: t('common.tableDensitySmall') },
    ],
    [t],
  );

  const toolbarButtons = useMemo(
    () => (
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
          content={
            <ColumnSettingsPanel
              tableKey={tableKey}
              tablePref={tablePref}
              columnMeta={columnMeta}
              activeHiddenSet={activeHiddenSet}
              columnWidths={committedWidths}
              onSetColumnWidth={setColumnWidth}
              onResetColumnWidth={resetColumnWidth}
              saveTablePreference={saveTablePreference}
            />
          }
        >
          <Tooltip title={t('common.tableColumns')}>
            <Button aria-label={t('common.tableColumns')} icon={<SettingOutlined />} />
          </Tooltip>
        </Popover>
      </Space>
    ),
    [
      activeHiddenSet,
      columnMeta,
      committedWidths,
      density,
      densityMenuItems,
      loading,
      onRefresh,
      resetColumnWidth,
      saveTablePreference,
      setColumnWidth,
      t,
      tableKey,
      tablePref,
      toolbarExtra,
    ],
  );

  const headerTitleNode = useMemo(
    () =>
      typeof title === 'string' ? (
        <Typography.Text strong style={{ fontSize: 15 }}>
          {title}
        </Typography.Text>
      ) : (
        title
      ),
    [title],
  );

  const scrollConfig = useMemo(() => ({ x: scrollX }), [scrollX]);

  const rowSelectionConfig = useMemo(
    () =>
      selection
        ? {
            selectedRowKeys: selection.selectedRowKeys,
            onChange: (keys: React.Key[]) => selection.onChange(keys),
          }
        : undefined,
    [selection],
  );

  const tableAlertRender = useMemo(
    () =>
      selection
        ? ({ selectedRowKeys }: { selectedRowKeys: React.Key[] }) =>
            t('common.tableSelectedCount', { count: selectedRowKeys.length })
        : (false as const),
    [selection, t],
  );

  const tableAlertOptionRender = useMemo(
    () =>
      selection
        ? ({ onCleanSelected }: { onCleanSelected: () => void }) => (
            <Button
              size="small"
              type="link"
              onClick={() => {
                selection.onChange([]);
                onCleanSelected();
              }}
            >
              {t('common.tableClearSelection')}
            </Button>
          )
        : (false as const),
    [selection, t],
  );

  const localeConfig = useMemo(
    () => ({
      emptyText: (
        <Empty
          image={Empty.PRESENTED_IMAGE_SIMPLE}
          description={error ? t('common.tableLoadError') : resolvedEmptyDescription}
        >
          {Boolean(error) && onRetry && (
            <Button size="small" onClick={onRetry}>
              {t('common.retry')}
            </Button>
          )}
        </Empty>
      ),
    }),
    [error, onRetry, resolvedEmptyDescription, t],
  );

  const paginationConfig = useMemo(
    () => ({
      current: page,
      pageSize,
      total,
      showSizeChanger: true,
      pageSizeOptions: PAGE_SIZE_OPTIONS,
      showTotal: (tot: number) => t('common.tableTotal', { total: tot }),
      onChange: onPageChange,
    }),
    [onPageChange, page, pageSize, t, total],
  );

  const toolBarRender = useCallback(
    () => [<React.Fragment key="toolbar">{toolbarButtons}</React.Fragment>],
    [toolbarButtons],
  );

  return (
    <div data-table-key={tableKey}>
      <ProTable<T>
        rowKey={rowKey as string | ((record: T) => React.Key)}
        search={false}
        options={false}
        headerTitle={headerTitleNode}
        toolBarRender={toolBarRender}
        cardProps={CARD_PROPS}
        size={density}
        columns={resizableColumns}
        components={tableComponents}
        dataSource={dataSource}
        loading={loading}
        scroll={scrollConfig}
        rowSelection={rowSelectionConfig}
        tableAlertRender={tableAlertRender}
        tableAlertOptionRender={tableAlertOptionRender}
        locale={localeConfig}
        pagination={paginationConfig}
      />
    </div>
  );
}

export const AdminTable = React.memo(AdminTableInner) as typeof AdminTableInner;
