import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { App as AntdApp } from 'antd';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { UserEditDrawer } from '@/features/organization/components/UserEditDrawer';
import type { UserSummaryDto } from '@/features/organization/types';
import { I18nProvider } from '@/shared/i18n';

const mockGetUser = vi.fn();
const mockCreateUser = vi.fn();
const mockUpdateUser = vi.fn();

vi.mock('@/features/organization/api', () => ({
  organizationApi: {
    getUser: (...args: unknown[]) => mockGetUser(...args),
    createUser: (...args: unknown[]) => mockCreateUser(...args),
    updateUser: (...args: unknown[]) => mockUpdateUser(...args),
  },
}));

vi.mock('@/shared/components/OrgSelectors', () => ({
  DepartmentTreeSelect: ({
    value,
    onChange,
  }: {
    value?: string | null;
    onChange?: (next: string | undefined) => void;
  }) => (
    <select
      aria-label="Primary Department"
      value={value ?? ''}
      onChange={(e) => onChange?.(e.target.value || undefined)}
    >
      <option value="">None</option>
      <option value="dept-1">Engineering</option>
      <option value="dept-2">Finance</option>
    </select>
  ),
  PositionSelect: ({
    departmentId,
    value,
    onChange,
  }: {
    departmentId?: string | null;
    value?: string | null;
    onChange?: (next: string | undefined) => void;
  }) => (
    <select
      aria-label="Primary Position"
      data-department-id={departmentId ?? ''}
      value={value ?? ''}
      onChange={(e) => onChange?.(e.target.value || undefined)}
    >
      <option value="">None</option>
      <option value="pos-1">Engineer</option>
      <option value="pos-2">Accountant</option>
    </select>
  ),
}));

function renderDrawer(props: {
  editingUserId: string | null;
  editingFallback?: UserSummaryDto | null;
  currentUserId?: string;
  onClose?: () => void;
  onRefreshCurrentUser?: () => Promise<unknown>;
}) {
  const qc = new QueryClient({
    defaultOptions: { queries: { retry: false }, mutations: { retry: false } },
  });
  const onClose = props.onClose ?? vi.fn();
  const onRefreshCurrentUser = props.onRefreshCurrentUser ?? vi.fn().mockResolvedValue(undefined);

  return {
    onClose,
    onRefreshCurrentUser,
    ...render(
      <MemoryRouter>
        <I18nProvider locale="en-US">
          <QueryClientProvider client={qc}>
            <AntdApp>
              <UserEditDrawer
                open
                editingUserId={props.editingUserId}
                editingFallback={props.editingFallback ?? null}
                currentUserId={props.currentUserId}
                onClose={onClose}
                onRefreshCurrentUser={onRefreshCurrentUser}
              />
            </AntdApp>
          </QueryClientProvider>
        </I18nProvider>
      </MemoryRouter>,
    ),
  };
}

describe('UserEditDrawer', () => {
  beforeEach(() => {
    mockGetUser.mockReset();
    mockCreateUser.mockReset();
    mockUpdateUser.mockReset();
  });

  it('creates a new user and closes on success', async () => {
    const user = userEvent.setup({ delay: null });
    mockCreateUser.mockResolvedValueOnce({ id: 'u-new' });

    const { onClose } = renderDrawer({ editingUserId: null });

    await user.type(screen.getByPlaceholderText('e.g. alex'), 'bob');
    await user.type(screen.getByPlaceholderText('e.g. Alex Smith'), 'Bob Lee');
    await user.type(screen.getByPlaceholderText('e.g. alex@company.local'), 'bob@company.local');
    await user.type(screen.getByPlaceholderText('8+ characters, mixed case and a number'), 'Secret123');
    await user.selectOptions(screen.getByLabelText('Primary Department'), 'dept-1');
    await user.selectOptions(screen.getByLabelText('Primary Position'), 'pos-1');

    await user.click(screen.getByRole('button', { name: 'Save' }));

    await waitFor(() => {
      expect(mockCreateUser).toHaveBeenCalledWith({
        userName: 'bob',
        displayName: 'Bob Lee',
        email: 'bob@company.local',
        departmentId: 'dept-1',
        positionId: 'pos-1',
        initialPassword: 'Secret123',
        mustChangePassword: true,
      });
    });

    await waitFor(() => {
      expect(onClose).toHaveBeenCalledTimes(1);
    });
  });

  it('clears position on department change, reveals transfer reason, updates user, and refreshes current user', async () => {
    const user = userEvent.setup({ delay: null });
    const existing: UserSummaryDto = {
      id: 'u-1',
      userName: 'alice',
      displayName: 'Alice',
      email: 'alice@company.local',
      departmentId: 'dept-1',
      departmentName: 'Engineering',
      positionId: 'pos-1',
      positionName: 'Engineer',
      isActive: true,
      roles: ['Admin'],
      createdAtUtc: '2026-01-01T00:00:00Z',
      isLockedOut: false,
      mustChangePassword: false,
    };
    mockGetUser.mockResolvedValue(existing);
    mockUpdateUser.mockResolvedValueOnce({ ...existing, departmentId: 'dept-2', positionId: null });

    const { onClose, onRefreshCurrentUser } = renderDrawer({
      editingUserId: 'u-1',
      editingFallback: existing,
      currentUserId: 'u-1',
    });

    await waitFor(() => {
      expect(screen.getByPlaceholderText('e.g. Alex Smith')).toHaveValue('Alice');
    });

    // Changing department clears positionId and reveals transfer notice + reason input
    await user.selectOptions(screen.getByLabelText('Primary Department'), 'dept-2');

    expect(screen.getByLabelText('Primary Position')).toHaveValue('');
    expect(await screen.findByText('Department and position changes will be recorded')).toBeInTheDocument();

    await user.type(
      screen.getByPlaceholderText('Optional reason for this reassignment'),
      'Cross-team rotation',
    );

    await user.click(screen.getByRole('button', { name: 'Save' }));

    await waitFor(() => {
      expect(mockUpdateUser).toHaveBeenCalledWith('u-1', {
        displayName: 'Alice',
        email: 'alice@company.local',
        departmentId: 'dept-2',
        positionId: null,
        transferReason: 'Cross-team rotation',
      });
    });

    await waitFor(() => {
      expect(onRefreshCurrentUser).toHaveBeenCalledTimes(1);
      expect(onClose).toHaveBeenCalledTimes(1);
    });
  });
});
