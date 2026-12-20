import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import {
  DepartmentTreeSelect,
  PositionSelect,
  UserSelect,
} from '@/shared/components/OrgSelectors';
import { I18nProvider } from '@/shared/i18n';

const mockGet = vi.fn();
let grantedPermissions = new Set<string>(['departments.read', 'positions.read', 'users.read']);

vi.mock('@/app/providers/AuthContext', () => ({
  useAuth: () => ({
    hasPermission: (code: string) => grantedPermissions.has(code),
  }),
  useAuthAccess: () => ({
    hasPermission: (code: string) => grantedPermissions.has(code),
  }),
}));

vi.mock('@/api/openapiClient', () => ({
  openapiClient: {
    GET: (...args: unknown[]) => mockGet(...args),
  },
  unwrapOpenApi: async <T,>(promise: Promise<{ data: T }>) => {
    const res = await promise;
    return res.data;
  },
}));

function renderWithProviders(ui: React.ReactNode) {
  const qc = new QueryClient({
    defaultOptions: { queries: { retry: false } },
  });
  return render(
    <I18nProvider locale="en-US">
      <QueryClientProvider client={qc}>{ui}</QueryClientProvider>
    </I18nProvider>,
  );
}

describe('OrgSelectors', () => {
  beforeEach(() => {
    mockGet.mockReset();
    grantedPermissions = new Set(['departments.read', 'positions.read', 'users.read']);
  });

  it('DepartmentTreeSelect disables and skips fetch without departments.read, and loads active/inactive tree when authorized', async () => {
    const user = userEvent.setup({ delay: null });
    grantedPermissions = new Set();

    const { unmount } = renderWithProviders(<DepartmentTreeSelect />);
    const disabledCombobox = screen.getByRole('combobox');
    expect(disabledCombobox).toBeDisabled();
    expect(mockGet).not.toHaveBeenCalled();
    unmount();

    grantedPermissions = new Set(['departments.read']);
    mockGet.mockResolvedValueOnce({
      data: [
        {
          id: 'dept-1',
          name: 'Engineering',
          code: 'ENG',
          isActive: true,
          children: [
            {
              id: 'dept-2',
              name: 'Legacy Ops',
              code: 'OPS',
              isActive: false,
              children: [],
            },
          ],
        },
      ],
    });

    const onChange = vi.fn();
    renderWithProviders(<DepartmentTreeSelect disableInactive onChange={onChange} />);

    await waitFor(() => {
      expect(mockGet).toHaveBeenCalledWith(
        '/api/v1/departments/tree',
        expect.objectContaining({ signal: expect.any(Object) }),
      );
    });

    const combobox = screen.getByRole('combobox');
    await user.click(combobox);

    expect(await screen.findByText('Engineering (ENG)')).toBeInTheDocument();
    expect(screen.getByText('Legacy Ops (OPS) [Inactive]')).toBeInTheDocument();

    await user.click(screen.getByText('Engineering (ENG)'));
    expect(onChange).toHaveBeenCalledWith('dept-1');
  });

  it('PositionSelect cascades on departmentId and shows historical fallback when assigned position is inactive', async () => {
    const { rerender } = renderWithProviders(
      <PositionSelect departmentId={null} value={null} />,
    );

    expect(screen.getByRole('combobox')).toBeDisabled();
    expect(screen.getByText('Select primary department first')).toBeInTheDocument();
    expect(mockGet).not.toHaveBeenCalled();

    mockGet.mockResolvedValueOnce({
      data: {
        items: [{ id: 'pos-1', code: 'DEV', name: 'Engineer', isActive: true }],
        page: 1,
        pageSize: 100,
        total: 1,
      },
    });

    rerender(
      <I18nProvider locale="en-US">
        <QueryClientProvider
          client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}
        >
          <PositionSelect
            departmentId="dept-1"
            value="pos-old"
            fallbackLabel="Retired Architect"
          />
        </QueryClientProvider>
      </I18nProvider>,
    );

    await waitFor(() => {
      expect(mockGet).toHaveBeenCalledWith(
        '/api/v1/positions',
        expect.objectContaining({
          params: {
            query: expect.objectContaining({
              departmentId: 'dept-1',
              isActive: true,
            }),
          },
        }),
      );
    });

    expect(
      await screen.findByText('Retired Architect [Historical/Inactive]'),
    ).toBeInTheDocument();
  });

  it('UserSelect loads users when authorized and emits selected user id', async () => {
    const user = userEvent.setup({ delay: null });
    mockGet.mockResolvedValueOnce({
      data: {
        items: [
          { id: 'u-1', userName: 'alice', displayName: 'Alice', isActive: true },
        ],
        page: 1,
        pageSize: 30,
        total: 1,
      },
    });

    const onChange = vi.fn();
    renderWithProviders(<UserSelect onChange={onChange} />);

    await waitFor(() => {
      expect(mockGet).toHaveBeenCalledWith(
        '/api/v1/users',
        expect.objectContaining({
          params: { query: expect.objectContaining({ page: 1, pageSize: 30 }) },
        }),
      );
    });

    await user.click(screen.getByRole('combobox'));
    await user.click(await screen.findByText('Alice (alice)'));
    expect(onChange).toHaveBeenCalledWith('u-1');
  });
});
