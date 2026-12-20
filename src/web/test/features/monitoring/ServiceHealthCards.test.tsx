import { render, screen } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import { I18nProvider } from '@/shared/i18n';
import { ServiceHealthCards, type ServiceHealthCardsProps } from '@/features/monitoring/components/ServiceHealthCards';

function createProps(): ServiceHealthCardsProps {
  return {
    service: {
      version: '1.2.3',
      edition: 'Full',
      uptimeSeconds: 3661,
      startedAtUtc: '2026-01-01T00:00:00Z',
      liveStatus: 'Healthy',
      dataSource: 'process',
    },
    database: {
      status: 'Ok',
      ready: true,
      durationMs: 12,
      pendingOutageStartedAtUtc: null,
      dataSource: 'db-health',
      lastSuccessAtUtc: '2026-01-02T00:00:00Z',
      lastAttemptAtUtc: '2026-01-02T00:00:01Z',
      isStale: false,
      errorSummary: null,
    },
    fileStorage: {
      status: 'Ok',
      enabled: true,
      ready: true,
      provider: 'Local',
      availableFreeSpaceBytes: 1024,
      dataSource: 'file-storage',
      lastSuccessAtUtc: '2026-01-02T00:00:00Z',
      lastAttemptAtUtc: '2026-01-02T00:00:01Z',
      isStale: false,
      errorSummary: null,
    },
    backgroundProcessing: {
      status: 'Ok',
      workerState: 'Active',
      activeServerCount: 2,
      totalWorkers: 2,
      dataSource: 'worker-health',
      lastSuccessAtUtc: '2026-01-02T00:00:00Z',
      lastAttemptAtUtc: '2026-01-02T00:00:01Z',
      isStale: false,
      errorSummary: null,
    },
    formatDateTime: (value) => `formatted ${value}`,
    formatBytes: (value) => `${value} B`,
    formatDuration: (value) => `${value}s`,
    renderSampleFooter: vi.fn(() => null),
  };
}

function renderCards(props: ServiceHealthCardsProps) {
  return render(
    <I18nProvider locale="en-US">
      <ServiceHealthCards {...props} />
    </I18nProvider>,
  );
}

describe('ServiceHealthCards', () => {
  it('shows healthy process and dependency readiness summaries', () => {
    const props = createProps();
    props.database.ready = false;

    renderCards(props);

    expect(screen.getByText('Alive')).toBeInTheDocument();
    expect(screen.getByText('Not Ready')).toBeInTheDocument();
    expect(screen.getByText('1.2.3 (Full)')).toBeInTheDocument();
    expect(screen.getByText(/Local · Available Disk Space.*1024 B/)).toBeInTheDocument();
  });

  it('preserves stale and failed sample metadata, including its error note', () => {
    const renderSampleFooter = vi.fn(
      (
        dataSource: string,
        lastSuccessAtUtc: string | null,
        _lastAttemptAtUtc: string | null,
        isStale: boolean,
        errorSummary: string | null,
      ) => (
        <span>
          {dataSource}|{lastSuccessAtUtc}|{isStale ? 'stale' : 'current'}|{errorSummary ?? ''}
        </span>
      ),
    );
    const props = createProps();
    props.database.status = 'Failed';
    props.database.isStale = true;
    props.database.errorSummary = 'Database sample failed';
    props.renderSampleFooter = renderSampleFooter;

    renderCards(props);

    expect(screen.getByText('Collection Failed')).toBeInTheDocument();
    expect(screen.getByText('Stale')).toBeInTheDocument();
    expect(
      screen.getByText('db-health|2026-01-02T00:00:00Z|stale|Database sample failed'),
    ).toBeInTheDocument();
    expect(renderSampleFooter).toHaveBeenCalledWith(
      'db-health',
      '2026-01-02T00:00:00Z',
      '2026-01-02T00:00:01Z',
      true,
      'Database sample failed',
    );
  });
});
