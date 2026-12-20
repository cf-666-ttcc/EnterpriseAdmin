import type { ReactNode } from 'react';
import { Table, type TableColumnsType } from 'antd';
import type { PermissionCatalogItem, MenuTreeNodeDto } from '../types';

export type RoleGrantMenuRow = Omit<MenuTreeNodeDto, 'children'> & {
  children?: RoleGrantMenuRow[];
};

export interface RoleGrantMenuTreeTableProps {
  columns: TableColumnsType<RoleGrantMenuRow>;
  rows: RoleGrantMenuRow[];
  loading: boolean;
  emptyText: ReactNode;
  expandedRowKeys: React.Key[];
  showExpandColumn: boolean;
  onExpandedRowKeysChange: (keys: React.Key[]) => void;
}

export function RoleGrantMenuTreeTable({
  columns,
  rows,
  loading,
  emptyText,
  expandedRowKeys,
  showExpandColumn,
  onExpandedRowKeysChange,
}: RoleGrantMenuTreeTableProps) {
  return (
    <Table<RoleGrantMenuRow>
      rowKey="id"
      columns={columns}
      dataSource={rows}
      loading={loading}
      pagination={false}
      size="small"
      virtual
      scroll={{ x: 850, y: 420 }}
      expandable={{
        expandedRowKeys,
        showExpandColumn,
        onExpandedRowsChange: (keys) => onExpandedRowKeysChange([...keys]),
      }}
      locale={{ emptyText }}
    />
  );
}

export interface RoleGrantCatalogTableProps {
  columns: TableColumnsType<PermissionCatalogItem>;
  rows: PermissionCatalogItem[];
  loading: boolean;
  emptyText: ReactNode;
}

export function RoleGrantCatalogTable({
  columns,
  rows,
  loading,
  emptyText,
}: RoleGrantCatalogTableProps) {
  return (
    <Table<PermissionCatalogItem>
      rowKey="code"
      columns={columns}
      dataSource={rows}
      loading={loading}
      pagination={false}
      size="small"
      virtual
      scroll={{ x: 930, y: 420 }}
      locale={{ emptyText }}
    />
  );
}
