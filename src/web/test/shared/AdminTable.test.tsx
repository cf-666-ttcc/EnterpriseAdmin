import { fireEvent, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import type { TableColumnsType } from 'antd';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { AdminTable } from '@/shared/components/AdminTable';
import { I18nProvider } from '@/shared/i18n';

const mockSaveTablePreference = vi.fn();
const mockGetTablePreference = vi.fn(() => ({}));

vi.mock('@/app/providers/UserPreferencesContext', () => ({
  useUserPreferences: () => ({
    getTablePreference: mockGetTablePreference,
    saveTablePreference: mockSaveTablePreference,
  }),
}));

vi.mock('@/app/providers/LayoutSettingsContext', () => ({
  useLayoutSettings: () => ({
    settings: { tableDensity: 'middle' },
  }),
}));

interface SampleRow {
  id: string;
  name: string;
  isActive: boolean;
  roles: string[];
  expiresAtUtc: string | null;
}

const SAMPLE_ROWS: SampleRow[] = [
  {
    id: 'row-1',
    name: 'Alice',
    isActive: false,
    roles: ['Admin', 'Auditor'],
    expiresAtUtc: null,
  },
];

function createColumns(): TableColumnsType<SampleRow> {
  return [
    {
      title: 'Name',
      dataIndex: 'name',
      key: 'name',
    },
    {
      title: 'Status',
      dataIndex: 'isActive',
      key: 'isActive',
      render: (active: boolean) => (active ? 'ENABLED_STATE' : 'DISABLED_STATE'),
    },
    {
      title: 'Roles',
      dataIndex: 'roles',
      key: 'roles',
      render: (roles: string[]) => roles.join(' / '),
    },
    {
      title: 'Expiry',
      dataIndex: 'expiresAtUtc',
      key: 'expiresAtUtc',
      render: (v: string | null) => (v ? v : 'NEVER_EXPIRES'),
    },
  ];
}

describe('AdminTable (ProTable integration)', () => {
  beforeEach(() => {
    mockSaveTablePreference.mockReset();
    mockGetTablePreference.mockReset();
    mockGetTablePreference.mockReturnValue({});
  });

  it('never calls saveTablePreference on mount or repeated re-renders with fresh columns', () => {
    const { rerender } = render(
      <I18nProvider locale="en-US">
        <AdminTable<SampleRow>
          tableKey="test.schedules"
          rowKey="id"
          title="Schedules"
          columns={createColumns()}
          dataSource={SAMPLE_ROWS}
          total={1}
          page={1}
          pageSize={20}
          onPageChange={() => {}}
        />
      </I18nProvider>,
    );

    // Re-render multiple times with fresh column references (as TanStack Query pages do)
    for (let i = 0; i < 3; i++) {
      rerender(
        <I18nProvider locale="en-US">
          <AdminTable<SampleRow>
            tableKey="test.schedules"
            rowKey="id"
            title="Schedules"
            columns={createColumns()}
            dataSource={SAMPLE_ROWS}
            total={1}
            page={1}
            pageSize={20}
            onPageChange={() => {}}
          />
        </I18nProvider>,
      );
    }

    expect(mockSaveTablePreference).not.toHaveBeenCalled();
  });

  it('passes raw field values (boolean false, string[], null) into Antd-style column render callbacks', () => {
    render(
      <I18nProvider locale="en-US">
        <AdminTable<SampleRow>
          tableKey="test.users"
          rowKey="id"
          columns={createColumns()}
          dataSource={SAMPLE_ROWS}
          total={1}
          page={1}
          pageSize={20}
          onPageChange={() => {}}
        />
      </I18nProvider>,
    );

    expect(screen.getByText('Alice')).toBeInTheDocument();
    expect(screen.getByText('DISABLED_STATE')).toBeInTheDocument();
    expect(screen.getByText('Admin / Auditor')).toBeInTheDocument();
    expect(screen.getByText('NEVER_EXPIRES')).toBeInTheDocument();
  });

  it('persists column visibility only on explicit user toggle in column settings popover', async () => {
    const user = userEvent.setup();
    render(
      <I18nProvider locale="en-US">
        <AdminTable<SampleRow>
          tableKey="test.positions"
          rowKey="id"
          columns={createColumns()}
          dataSource={SAMPLE_ROWS}
          total={1}
          page={1}
          pageSize={20}
          onPageChange={() => {}}
        />
      </I18nProvider>,
    );

    expect(mockSaveTablePreference).not.toHaveBeenCalled();

    const columnSettingsBtn = screen.getByRole('button', { name: 'Columns' });
    await user.click(columnSettingsBtn);

    const statusCheckbox = await screen.findByRole('checkbox', { name: 'Status' });
    await user.click(statusCheckbox);

    expect(mockSaveTablePreference).toHaveBeenCalledTimes(1);
    expect(mockSaveTablePreference).toHaveBeenCalledWith(
      'test.positions',
      expect.objectContaining({ hiddenColumns: ['isActive'] }),
    );
  });

  it('reorders columns within the same fixed group and disables crossing fixed boundaries', async () => {
    const user = userEvent.setup({ delay: null });
    const colsWithFixed: TableColumnsType<SampleRow> = [
      { title: 'Name', dataIndex: 'name', key: 'name', fixed: 'left' },
      { title: 'Status', dataIndex: 'isActive', key: 'isActive' },
      { title: 'Roles', dataIndex: 'roles', key: 'roles' },
      { title: 'Actions', key: 'actions', fixed: 'right', render: () => 'Edit' },
    ];

    render(
      <I18nProvider locale="en-US">
        <AdminTable<SampleRow>
          tableKey="test.fixedCols"
          rowKey="id"
          columns={colsWithFixed}
          dataSource={SAMPLE_ROWS}
          total={1}
          page={1}
          pageSize={20}
          onPageChange={() => {}}
        />
      </I18nProvider>,
    );

    await user.click(screen.getByRole('button', { name: 'Columns' }));

    // Left-fixed Name cannot move down into unfixed group; Actions cannot move up into unfixed group
    expect(await screen.findByRole('button', { name: 'Move Name down' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Move Actions up' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Move Status up' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Move Roles down' })).toBeDisabled();

    // Unfixed Status can move down past Roles
    await user.click(screen.getByRole('button', { name: 'Move Status down' }));
    expect(mockSaveTablePreference).toHaveBeenCalledWith(
      'test.fixedCols',
      expect.objectContaining({ columnOrder: ['name', 'roles', 'isActive', 'actions'] }),
    );
  });

  it('renders error alert and invokes onRetry when error is provided', async () => {
    const user = userEvent.setup();
    const onRetry = vi.fn();

    render(
      <I18nProvider locale="en-US">
        <AdminTable<SampleRow>
          tableKey="test.error"
          rowKey="id"
          title="Users"
          columns={createColumns()}
          dataSource={[]}
          error={new Error('Network down')}
          onRetry={onRetry}
          total={0}
          page={1}
          pageSize={20}
          onPageChange={() => {}}
        />
      </I18nProvider>,
    );

    const retryBtn = screen.getByRole('button', { name: 'Retry' });
    await user.click(retryBtn);
    expect(onRetry).toHaveBeenCalledTimes(1);
  });

  it('persists column width via header drag, keyboard arrows, double-click reset, and column settings input', async () => {
    const user = userEvent.setup({ delay: null });
    mockGetTablePreference.mockReturnValue({ columnWidths: { name: 160 } });

    render(
      <I18nProvider locale="en-US">
        <AdminTable<SampleRow>
          tableKey="test.resize"
          rowKey="id"
          columns={createColumns()}
          dataSource={SAMPLE_ROWS}
          total={1}
          page={1}
          pageSize={20}
          onPageChange={() => {}}
        />
      </I18nProvider>,
    );

    const handle = screen.getByTestId('col-resize-handle-name');
    const th = handle.closest('th')!;
    vi.spyOn(th, 'getBoundingClientRect').mockReturnValue({
      width: 160,
      height: 40,
      top: 0,
      left: 0,
      bottom: 40,
      right: 160,
      x: 0,
      y: 0,
      toJSON: () => ({}),
    });

    // Drag header handle +60px -> 220
    fireEvent.mouseDown(handle, { button: 0, clientX: 160 });
    fireEvent.mouseMove(window, { clientX: 220 });
    fireEvent.mouseUp(window, { clientX: 220 });

    expect(mockSaveTablePreference).toHaveBeenCalledWith(
      'test.resize',
      expect.objectContaining({ columnWidths: { name: 220 } }),
    );

    // Keyboard ArrowRight +16px -> 176 (mocked persisted value is still 160)
    mockSaveTablePreference.mockClear();
    fireEvent.keyDown(handle, { key: 'ArrowRight' });
    expect(mockSaveTablePreference).toHaveBeenCalledWith(
      'test.resize',
      expect.objectContaining({ columnWidths: { name: 176 } }),
    );

    // Double-click handle resets custom width
    mockSaveTablePreference.mockClear();
    fireEvent.doubleClick(handle);
    expect(mockSaveTablePreference).toHaveBeenCalledWith(
      'test.resize',
      expect.objectContaining({ columnWidths: undefined }),
    );

    // Column settings popover manual InputNumber width entry
    mockSaveTablePreference.mockClear();
    await user.click(screen.getByRole('button', { name: 'Columns' }));
    const widthInput = await screen.findByTestId('col-width-input-isActive');
    await user.clear(widthInput);
    await user.type(widthInput, '260');
    fireEvent.blur(widthInput);

    expect(mockSaveTablePreference).toHaveBeenCalledWith(
      'test.resize',
      expect.objectContaining({ columnWidths: { name: 160, isActive: 260 } }),
    );
  });

  it('does not override fixed header sticky positioning with inline position: relative', () => {
    const colsWithFixed: TableColumnsType<SampleRow> = [
      { title: 'Name', dataIndex: 'name', key: 'name' },
      { title: 'Actions', key: 'actions', fixed: 'right', render: () => 'Edit' },
    ];

    render(
      <I18nProvider locale="en-US">
        <AdminTable<SampleRow>
          tableKey="test.stickyHeader"
          rowKey="id"
          columns={colsWithFixed}
          dataSource={SAMPLE_ROWS}
          total={1}
          page={1}
          pageSize={20}
          onPageChange={() => {}}
        />
      </I18nProvider>,
    );

    const actionsTh = screen.getByTestId('col-resize-handle-actions').closest('th')!;
    expect(actionsTh.style.position).toBe('');
  });
});
