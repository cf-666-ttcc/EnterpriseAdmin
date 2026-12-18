import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { App as AntdApp } from 'antd';
import { MemoryRouter } from 'react-router-dom';
import { describe, expect, it, vi } from 'vitest';
import { EditDrawer } from '@/shared/components/EditDrawer';
import { I18nProvider } from '@/shared/i18n';

describe('EditDrawer', () => {
  it('closes immediately when clean and prompts discard confirmation when dirty', async () => {
    const user = userEvent.setup({ delay: null });
    const onCloseClean = vi.fn();

    const { rerender } = render(
      <MemoryRouter>
        <I18nProvider locale="en-US">
          <AntdApp>
            <EditDrawer
              open
              title="Edit Item"
              isDirty={false}
              onClose={onCloseClean}
              onSubmit={() => {}}
            >
              <div>Body</div>
            </EditDrawer>
          </AntdApp>
        </I18nProvider>
      </MemoryRouter>,
    );

    await user.click(screen.getByRole('button', { name: 'Cancel' }));
    expect(onCloseClean).toHaveBeenCalledTimes(1);

    const onCloseDirty = vi.fn();
    rerender(
      <MemoryRouter>
        <I18nProvider locale="en-US">
          <AntdApp>
            <EditDrawer
              open
              title="Edit Item"
              isDirty
              onClose={onCloseDirty}
              onSubmit={() => {}}
            >
              <div>Body</div>
            </EditDrawer>
          </AntdApp>
        </I18nProvider>
      </MemoryRouter>,
    );

    await user.click(screen.getByRole('button', { name: 'Cancel' }));
    expect(
      await screen.findByText('You have unsaved changes in this form. Closing will discard them.'),
    ).toBeInTheDocument();
    expect(onCloseDirty).not.toHaveBeenCalled();

    await user.click(screen.getByRole('button', { name: 'Discard Changes' }));
    await waitFor(() => {
      expect(onCloseDirty).toHaveBeenCalledTimes(1);
    });
  });

  it('displays conflict reload banner and loadError retry state', async () => {
    const user = userEvent.setup({ delay: null });
    const onReloadConflict = vi.fn();
    const onRetryLoad = vi.fn();

    const { rerender } = render(
      <MemoryRouter>
        <I18nProvider locale="en-US">
          <AntdApp>
            <EditDrawer
              open
              title="Edit Schedule"
              conflictMessage="Modified by another admin"
              onReloadConflict={onReloadConflict}
              onClose={() => {}}
              onSubmit={() => {}}
            >
              <div>Body</div>
            </EditDrawer>
          </AntdApp>
        </I18nProvider>
      </MemoryRouter>,
    );

    expect(screen.getByText('Record Version Changed')).toBeInTheDocument();
    expect(screen.getByText('Modified by another admin')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Reload' }));
    expect(onReloadConflict).toHaveBeenCalledTimes(1);

    rerender(
      <MemoryRouter>
        <I18nProvider locale="en-US">
          <AntdApp>
            <EditDrawer
              open
              title="Edit Schedule"
              loadError={new Error('Detail fetch failed')}
              onRetryLoad={onRetryLoad}
              onClose={() => {}}
              onSubmit={() => {}}
            >
              <div>Body</div>
            </EditDrawer>
          </AntdApp>
        </I18nProvider>
      </MemoryRouter>,
    );

    expect(screen.getByText('Failed to load details')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Save' })).toBeDisabled();
    await user.click(screen.getByRole('button', { name: 'Retry' }));
    expect(onRetryLoad).toHaveBeenCalledTimes(1);
  });
});
