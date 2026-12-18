import React from 'react';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { Form, Input } from 'antd';
import { describe, expect, it, vi } from 'vitest';
import { SearchForm } from '@/shared/components/SearchForm';
import { I18nProvider } from '@/shared/i18n';

interface FilterValues {
  keyword?: string;
  extra?: string;
}

const SearchFormHarness: React.FC<{
  onSearch: (values: FilterValues) => void;
  onReset: () => void;
  withAdvanced?: boolean;
}> = ({ onSearch, onReset, withAdvanced = false }) => {
  const [form] = Form.useForm<FilterValues>();
  return (
    <I18nProvider locale="en-US">
      <SearchForm<FilterValues>
        form={form}
        onSearch={onSearch}
        onReset={onReset}
        primaryFields={
          <Form.Item name="keyword" label="Keyword">
            <Input placeholder="Enter keyword" style={{ width: 200 }} />
          </Form.Item>
        }
        advancedFields={
          withAdvanced ? (
            <Form.Item name="extra" label="Advanced Field">
              <Input placeholder="Enter advanced" style={{ width: 200 }} />
            </Form.Item>
          ) : undefined
        }
      />
    </I18nProvider>
  );
};

describe('SearchForm (QueryFilter + ProCard)', () => {
  it('submits entered filter values and resets form cleanly', async () => {
    const user = userEvent.setup({ delay: null });
    const onSearch = vi.fn();
    const onReset = vi.fn();

    const { container } = render(
      <SearchFormHarness onSearch={onSearch} onReset={onReset} />,
    );

    expect(container.querySelector('.admin-search-form')).toBeInTheDocument();

    const input = screen.getByPlaceholderText('Enter keyword');
    await user.type(input, 'payroll');

    await user.click(screen.getByRole('button', { name: 'Search' }));
    await waitFor(() => {
      expect(onSearch).toHaveBeenCalledWith(expect.objectContaining({ keyword: 'payroll' }));
    });

    await user.click(screen.getByRole('button', { name: 'Reset' }));
    await waitFor(() => {
      expect(onReset).toHaveBeenCalledTimes(1);
    });
    await waitFor(() => {
      expect(screen.getByPlaceholderText('Enter keyword')).toHaveValue('');
    });
  });

  it('toggles advanced filter fields when advancedFields are provided', async () => {
    const user = userEvent.setup();
    render(
      <SearchFormHarness onSearch={() => {}} onReset={() => {}} withAdvanced />,
    );

    const expandToggle = screen.getByText('Advanced Filters');
    await user.click(expandToggle);

    expect(await screen.findByPlaceholderText('Enter advanced')).toBeVisible();
    expect(screen.getByText('Collapse')).toBeInTheDocument();
  });
});
