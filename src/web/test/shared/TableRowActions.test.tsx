import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { App as AntdApp } from 'antd';
import { describe, expect, it, vi } from 'vitest';
import { TableRowActions, type TableRowActionItem } from '@/shared/components/TableRowActions';
import { I18nProvider } from '@/shared/i18n';

function renderActions(items: readonly (TableRowActionItem | false | null | undefined)[]) {
  return render(
    <I18nProvider locale="zh-CN">
      <AntdApp>
        <TableRowActions items={items} moreTestId="row-more" />
      </AntdApp>
    </I18nProvider>,
  );
}

describe('TableRowActions', () => {
  it('renders up to 3 visible items inline without an ellipsis button', () => {
    renderActions([
      { key: 'detail', label: '详情', onClick: vi.fn() },
      false,
      null,
      { key: 'edit', label: '编辑', onClick: vi.fn() },
      undefined,
      { key: 'roles', label: '角色', onClick: vi.fn() },
    ]);

    expect(screen.getByRole('button', { name: '详情' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: '编辑' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: '角色' })).toBeInTheDocument();
    expect(screen.queryByTestId('row-more')).not.toBeInTheDocument();
  });

  it('collapses items beyond 3 into the ellipsis menu and supports confirm dialogs', async () => {
    const user = userEvent.setup({ delay: null });
    const onReset = vi.fn();
    const onDisable = vi.fn();
    const onLocked = vi.fn();

    renderActions([
      { key: 'detail', label: '详情', onClick: vi.fn() },
      { key: 'edit', label: '编辑', onClick: vi.fn() },
      { key: 'roles', label: '角色', onClick: vi.fn() },
      { key: 'reset', label: '重置密码', onClick: onReset, testId: 'action-reset' },
      { key: 'disabled', label: '受限操作', disabled: true, onClick: onLocked },
      {
        key: 'disable',
        label: '禁用',
        danger: true,
        confirm: {
          title: '确认禁用账号？',
          description: '禁用后立即失效',
          onConfirm: onDisable,
        },
      },
    ]);

    expect(screen.getByRole('button', { name: '详情' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: '编辑' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: '角色' })).toBeInTheDocument();
    expect(screen.queryByText('重置密码')).not.toBeInTheDocument();
    expect(screen.queryByText('禁用')).not.toBeInTheDocument();

    const moreBtn = screen.getByTestId('row-more');
    expect(moreBtn).toHaveAttribute('aria-label', '更多操作');

    await user.click(moreBtn);
    await user.click(await screen.findByTestId('action-reset'));
    expect(onReset).toHaveBeenCalledTimes(1);

    await user.click(moreBtn);
    const disabledItem = await screen.findByText('受限操作');
    await user.click(disabledItem);
    expect(onLocked).not.toHaveBeenCalled();

    await user.click(await screen.findByText('禁用'));
    const dialog = await screen.findByRole('dialog');
    expect(within(dialog).getByText('禁用后立即失效')).toBeInTheDocument();
    await user.click(within(dialog).getByRole('button', { name: /确\s*[定认]/ }));
    await waitFor(() => {
      expect(onDisable).toHaveBeenCalledTimes(1);
    });
  });
});
