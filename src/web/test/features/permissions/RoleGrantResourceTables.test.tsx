import { render, screen } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import {
  RoleGrantCatalogTable,
  RoleGrantMenuTreeTable,
  type RoleGrantMenuRow,
} from '@/features/permissions/components/RoleGrantResourceTables';

const columns = [{ title: 'Name', dataIndex: 'title', key: 'title' }];

const menuRows: RoleGrantMenuRow[] = [
  {
    id: 'root',
    parentId: null,
    type: 'Directory',
    code: 'root',
    title: 'Root menu',
    path: null,
    componentKey: null,
    icon: null,
    permissionCode: null,
    supportsDataScope: false,
    sortOrder: 0,
    isVisible: true,
    isActive: true,
    isPublic: false,
    isSystemProtected: false,
    rowVersion: 'v1',
    children: [
      {
        id: 'child',
        parentId: 'root',
        type: 'Menu',
        code: 'child',
        title: 'Child menu',
        path: null,
        componentKey: null,
        icon: null,
        permissionCode: null,
        supportsDataScope: false,
        sortOrder: 0,
        isVisible: true,
        isActive: true,
        isPublic: false,
        isSystemProtected: false,
        rowVersion: 'v1',
      },
    ],
  },
];

describe('RoleGrantResourceTables', () => {
  it('renders the controlled menu expansion supplied by the drawer', () => {
    render(
      <RoleGrantMenuTreeTable
        columns={columns}
        rows={menuRows}
        loading={false}
        emptyText="No menus"
        expandedRowKeys={['root']}
        showExpandColumn
        onExpandedRowKeysChange={() => undefined}
      />,
    );

    expect(screen.getByText('Root menu')).toBeInTheDocument();
    expect(screen.getByText('Child menu')).toBeInTheDocument();
  });

  it('shows the empty text provided by the drawer for the API table', () => {
    render(
      <RoleGrantCatalogTable
        columns={[]}
        rows={[]}
        loading={false}
        emptyText={<span>No API permissions</span>}
      />,
    );

    expect(screen.getByText('No API permissions')).toBeInTheDocument();
  });
});
