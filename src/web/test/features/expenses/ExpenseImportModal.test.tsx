import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { App as AntdApp } from 'antd';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { ExpenseImportModal, parseCsvRows } from '@/features/expenses/components/ExpenseImportModal';
import enExpenses from '@/features/expenses/locales/en-US';
import zhExpenses from '@/features/expenses/locales/zh-CN';
import { I18nProvider, registerFeatureMessages } from '@/shared/i18n';

registerFeatureMessages(zhExpenses, enExpenses);

const mockImportDrafts = vi.fn();

vi.mock('@/features/expenses/api', () => ({
  expenseApi: {
    importDrafts: (...args: unknown[]) => mockImportDrafts(...args),
  },
}));

describe('ExpenseImportModal parseCsvRows (papaparse)', () => {
  it('parses RFC 4180 quoted commas, escaped quotes, CRLF, and UTF-8 BOM', () => {
    const csv = [
      '\uFEFFcurrency,amount,reason',
      'CNY,120.50,"Beijing, ""HQ"" client lunch"',
      'usd,88.00,Taxi to airport',
      '',
      'EUR,45.25,"Hotel, breakfast included"',
    ].join('\r\n');

    const result = parseCsvRows(csv);
    expect(result.globalError).toBeUndefined();
    expect(result.rows).toHaveLength(3);
    expect(result.rows[0]).toMatchObject({
      rowNumber: 1,
      currency: 'CNY',
      amount: '120.50',
      reason: 'Beijing, "HQ" client lunch',
      errorKeys: [],
    });
    expect(result.rows[1]).toMatchObject({
      rowNumber: 2,
      currency: 'USD',
      amount: '88.00',
      reason: 'Taxi to airport',
      errorKeys: [],
    });
    expect(result.rows[2]).toMatchObject({
      rowNumber: 3,
      currency: 'EUR',
      amount: '45.25',
      reason: 'Hotel, breakfast included',
      errorKeys: [],
    });
  });

  it('recognizes Chinese headers and rejects header-only or empty CSV', () => {
    expect(parseCsvRows('   \r\n  ').globalError).toBeTruthy();
    expect(parseCsvRows('币种,金额,申请事由\r\n').globalError).toBeTruthy();

    const parsed = parseCsvRows('币种,金额,事由\nCNY,50,办公用品');
    expect(parsed.globalError).toBeUndefined();
    expect(parsed.rows).toHaveLength(1);
    expect(parsed.rows[0]?.reason).toBe('办公用品');
  });

  it('flags invalid currency, invalid amount, and short reason per row', () => {
    const parsed = parseCsvRows('JPY,-10,a\nCNY,10.123,valid reason');
    expect(parsed.globalError).toBeUndefined();
    expect(parsed.rows[0]?.errorKeys).toEqual([
      'expenses.import.currencyInvalid',
      'expenses.import.amountInvalid',
      'expenses.import.reasonMin',
    ]);
    expect(parsed.rows[1]?.errorKeys).toEqual(['expenses.import.amountInvalid']);
  });

  it('rejects batches exceeding 500 rows', () => {
    const lines = Array.from({ length: 501 }, (_, i) => `CNY,10.00,Item ${i + 1}`);
    const parsed = parseCsvRows(lines.join('\n'));
    expect(parsed.rows).toHaveLength(0);
    expect(parsed.globalError).toBeTruthy();
  });
});

describe('ExpenseImportModal interactive flow', () => {
  beforeEach(() => {
    mockImportDrafts.mockReset();
  });

  it('previews sample rows and queues an import job with batchKey', async () => {
    const user = userEvent.setup({ delay: null });
    mockImportDrafts.mockResolvedValueOnce({
      jobId: 'job-12345678-abcd',
      statusUrl: '/api/v1/jobs/job-12345678-abcd',
    });

    const qc = new QueryClient({
      defaultOptions: { queries: { retry: false }, mutations: { retry: false } },
    });

    render(
      <MemoryRouter>
        <I18nProvider locale="en-US">
          <QueryClientProvider client={qc}>
            <AntdApp>
              <ExpenseImportModal open onClose={() => {}} />
            </AntdApp>
          </QueryClientProvider>
        </I18nProvider>
      </MemoryRouter>,
    );

    await user.click(screen.getByRole('button', { name: 'Next: Preview and Validate' }));
    expect(await screen.findByText(/Validation passed\. Drafts ready to queue: 2/)).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Queue Import' }));

    await waitFor(() => {
      expect(mockImportDrafts).toHaveBeenCalledWith(
        expect.objectContaining({
          batchKey: expect.stringMatching(/^web-/),
          rows: [
            { rowNumber: 1, currency: 'CNY', amount: '120.00', reason: 'Business travel' },
            { rowNumber: 2, currency: 'CNY', amount: '350.50', reason: 'Client dinner' },
          ],
        }),
      );
    });

    expect(await screen.findByText('Expense Draft Import Queued')).toBeInTheDocument();
  });
});
