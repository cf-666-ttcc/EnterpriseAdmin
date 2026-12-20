import { render, screen } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { I18nProvider } from '@/shared/i18n';
import { UnconfiguredSourcesCard } from '@/features/monitoring/components/UnconfiguredSourcesCard';

describe('UnconfiguredSourcesCard', () => {
  it('shows each source note and preserves its collected status', () => {
    render(
      <I18nProvider locale="en-US">
        <UnconfiguredSourcesCard
          sources={{
            historyQueryConfigured: false,
            historyQueryStatus: 'NotConfigured',
            historyQueryNote: 'History storage is not configured.',
            otlpExportConfigured: false,
            hostMetricsStatus: 'NotCollected',
            hostMetricsNote: 'Host metrics are not collected.',
            dbResourceMetricsStatus: 'Failed',
            dbResourceMetricsNote: 'Database resource metrics failed.',
          }}
        />
      </I18nProvider>,
    );

    expect(screen.getByText('History storage is not configured.')).toBeInTheDocument();
    expect(screen.getByText('Host metrics are not collected.')).toBeInTheDocument();
    expect(screen.getByText('Database resource metrics failed.')).toBeInTheDocument();
    expect(screen.getByText('Not Configured')).toBeInTheDocument();
    expect(screen.getByText('Not Collected')).toBeInTheDocument();
    expect(screen.getByText('Collection Failed')).toBeInTheDocument();
  });
});
