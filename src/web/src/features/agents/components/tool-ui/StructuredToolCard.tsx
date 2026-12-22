import React, { useMemo, useState } from 'react';
import { App as AntdApp } from 'antd';
import {
  AlertOutlined,
  BookOutlined,
  CheckCircleFilled,
  CloseCircleFilled,
  DashboardOutlined,
  DeleteOutlined,
  FileSearchOutlined,
  LinkOutlined,
} from '@ant-design/icons';
import { useNavigate } from 'react-router-dom';
import { ApiError } from '@/api/client';
import { useI18n } from '@/shared/i18n';
import { agentsApi } from '../../api';
import { isKnowledgeSearchToolName, tryParseToolObject } from './structuredToolUtils';

export interface StructuredToolCardProps {
  toolName: string;
  argsText?: string;
  result?: unknown;
  isError?: boolean;
  onOpenMemories?: () => void;
}

function readNum(obj: Record<string, unknown>, ...keys: string[]): number | null {
  for (const key of keys) {
    const val = obj[key];
    if (typeof val === 'number' && Number.isFinite(val)) return val;
  }
  return null;
}

function readStr(obj: Record<string, unknown>, ...keys: string[]): string | null {
  for (const key of keys) {
    const val = obj[key];
    if (typeof val === 'string' && val.trim().length > 0) return val.trim();
  }
  return null;
}

const LogHealthSummaryToolCard: React.FC<{ data: Record<string, unknown> }> = ({ data }) => {
  const { t } = useI18n();
  const navigate = useNavigate();

  const categories = tryParseToolObject(data.categories);
  const access = tryParseToolObject(categories?.access);
  const exceptions = tryParseToolObject(categories?.exceptions);
  const auth = tryParseToolObject(categories?.auth);
  const policyHits = tryParseToolObject(categories?.policyHits);
  const outboundHttp = tryParseToolObject(categories?.outboundHttp);
  const systemEvents = tryParseToolObject(categories?.systemEvents);

  const lookbackHours = readNum(data, 'lookbackHours') ?? 24;
  const healthLevel = readStr(data, 'healthLevel') ?? 'Healthy';
  const totalEvents = readNum(data, 'totalEvents') ?? 0;
  const totalAbnormal = readNum(data, 'totalAbnormal') ?? 0;
  const exceptionCount = readNum(exceptions ?? {}, 'total') ?? 0;
  const status5xx = readNum(access ?? {}, 'status5xx') ?? 0;
  const slowCount = readNum(access ?? {}, 'slowCount') ?? 0;
  const securityDenials =
    (readNum(auth ?? {}, 'failed') ?? 0) + (readNum(policyHits ?? {}, 'denied') ?? 0);
  const asyncFailures =
    (readNum(outboundHttp ?? {}, 'failed') ?? 0) + (readNum(systemEvents ?? {}, 'failed') ?? 0);

  return (
    <div
      className="aui-tool-card"
      data-testid="agent-tool-card-log-health"
      data-aui-quote-selectable="false"
    >
      <div className="aui-tool-card-header">
        <FileSearchOutlined />
        <span>{t('agents.toolCardLogHealthTitle', { hours: lookbackHours })}</span>
        <button
          type="button"
          className="agent-wb-action-btn"
          style={{ marginLeft: 'auto', fontSize: 11 }}
          onClick={() => navigate('/logging/correlation')}
        >
          <LinkOutlined /> {t('agents.toolCardLogHealthOpenCorrelation')}
        </button>
      </div>
      <div className="aui-tool-kpi-grid">
        <div className="aui-tool-kpi-item">
          <span className="aui-tool-kpi-label">{t('agents.toolCardLogHealthLevel')}</span>
          <span
            className={`aui-tool-kpi-value${healthLevel === 'Critical' ? ' is-danger' : healthLevel === 'Warning' ? ' is-warn' : ''}`}
          >
            {healthLevel}
          </span>
        </div>
        <div className="aui-tool-kpi-item">
          <span className="aui-tool-kpi-label">{t('agents.toolCardLogHealthTotal')}</span>
          <span className="aui-tool-kpi-value">{totalEvents.toLocaleString()}</span>
        </div>
        <div className="aui-tool-kpi-item">
          <span className="aui-tool-kpi-label">{t('agents.toolCardLogHealthAbnormal')}</span>
          <span className={`aui-tool-kpi-value${totalAbnormal > 0 ? ' is-danger' : ''}`}>
            {totalAbnormal.toLocaleString()}
          </span>
        </div>
        <div className="aui-tool-kpi-item">
          <span className="aui-tool-kpi-label">{t('agents.toolCardLogHealthExceptions')}</span>
          <span className={`aui-tool-kpi-value${exceptionCount > 0 ? ' is-danger' : ''}`}>
            {exceptionCount.toLocaleString()}
          </span>
        </div>
        <div className="aui-tool-kpi-item">
          <span className="aui-tool-kpi-label">{t('agents.toolCardLogHealthHttp5xxSlow')}</span>
          <span
            className={`aui-tool-kpi-value${status5xx > 0 ? ' is-danger' : slowCount > 0 ? ' is-warn' : ''}`}
          >
            {status5xx} / {slowCount}
          </span>
        </div>
        <div className="aui-tool-kpi-item">
          <span className="aui-tool-kpi-label">{t('agents.toolCardLogHealthSecurityAsync')}</span>
          <span
            className={`aui-tool-kpi-value${asyncFailures > 0 ? ' is-danger' : securityDenials > 0 ? ' is-warn' : ''}`}
          >
            {securityDenials} / {asyncFailures}
          </span>
        </div>
      </div>
    </div>
  );
};

const OperationalOverviewToolCard: React.FC<{ data: Record<string, unknown> }> = ({ data }) => {
  const { t } = useI18n();
  const alertsObj = tryParseToolObject(data.alerts) ?? data;
  const jobsObj = tryParseToolObject(data.jobs) ?? data;
  const trafficObj = tryParseToolObject(data.traffic) ?? tryParseToolObject(data.http) ?? data;

  const activeAlerts = readNum(alertsObj, 'activeCount', 'openCount', 'activeAlerts') ?? 0;
  const failedJobs = readNum(jobsObj, 'failedCount', 'failedJobs', 'recentFailedCount') ?? 0;
  const healthStatus =
    readStr(data, 'overallStatus', 'healthStatus', 'status')
    ?? (activeAlerts > 0 ? 'Warning' : 'Healthy');
  const totalRequests = readNum(trafficObj, 'totalRequests', 'requestCount', 'requests');

  return (
    <div
      className="aui-tool-card"
      data-testid="agent-tool-card-overview"
      data-aui-quote-selectable="false"
    >
      <div className="aui-tool-card-header">
        <DashboardOutlined />
        <span>{t('agents.toolCardOverviewTitle')}</span>
      </div>
      <div className="aui-tool-kpi-grid">
        <div className="aui-tool-kpi-item">
          <span className="aui-tool-kpi-label">{t('agents.toolCardOverviewHealth')}</span>
          <span className="aui-tool-kpi-value">{healthStatus}</span>
        </div>
        <div className="aui-tool-kpi-item">
          <span className="aui-tool-kpi-label">{t('agents.toolCardOverviewActiveAlerts')}</span>
          <span className={`aui-tool-kpi-value${activeAlerts > 0 ? ' is-warn' : ''}`}>
            {activeAlerts}
          </span>
        </div>
        <div className="aui-tool-kpi-item">
          <span className="aui-tool-kpi-label">{t('agents.toolCardOverviewFailedJobs')}</span>
          <span className={`aui-tool-kpi-value${failedJobs > 0 ? ' is-danger' : ''}`}>
            {failedJobs}
          </span>
        </div>
        {totalRequests !== null && (
          <div className="aui-tool-kpi-item">
            <span className="aui-tool-kpi-label">{t('agents.toolCardOverviewRequests')}</span>
            <span className="aui-tool-kpi-value">{totalRequests.toLocaleString()}</span>
          </div>
        )}
      </div>
    </div>
  );
};

const AlertsListToolCard: React.FC<{ data: Record<string, unknown> }> = ({ data }) => {
  const { t } = useI18n();
  const navigate = useNavigate();

  const itemsRaw = Array.isArray(data.items)
    ? data.items
    : readStr(data, 'id', 'ruleName')
      ? [data]
      : [];
  const total = readNum(data, 'total', 'returnedCount') ?? itemsRaw.length;
  const rows = itemsRaw
    .map((item) => tryParseToolObject(item))
    .filter((item): item is Record<string, unknown> => item !== null)
    .slice(0, 6);

  return (
    <div
      className="aui-tool-card"
      data-testid="agent-tool-card-alerts"
      data-aui-quote-selectable="false"
    >
      <div className="aui-tool-card-header">
        <AlertOutlined />
        <span>{t('agents.toolCardAlertsTitle', { total })}</span>
        <button
          type="button"
          className="agent-wb-action-btn"
          style={{ marginInlineStart: 'auto' }}
          onClick={() => navigate('/monitoring/alerts')}
        >
          <LinkOutlined />
          <span>{t('agents.toolCardAlertsViewAll')}</span>
        </button>
      </div>
      {rows.length === 0 ? (
        <div className="aui-tool-card-empty">{t('agents.toolCardAlertsEmpty')}</div>
      ) : (
        <div className="aui-tool-alert-list">
          {rows.map((row, idx) => {
            const severity = (readStr(row, 'severity') ?? 'Info').toLowerCase();
            const status = readStr(row, 'status') ?? '-';
            const title = readStr(row, 'ruleName', 'title', 'ruleKey') ?? `Alert #${idx + 1}`;
            const summary = readStr(row, 'message', 'summary');
            const id = readStr(row, 'id') ?? `${idx}`;
            return (
              <div key={id} className="aui-tool-alert-row">
                <span className={`aui-severity-pill is-${severity}`}>{severity.toUpperCase()}</span>
                <div className="aui-tool-alert-body">
                  <div className="aui-tool-alert-title">{title}</div>
                  {summary && <div className="aui-tool-alert-desc">{summary}</div>}
                </div>
                <span className="aui-tool-alert-status">{status}</span>
              </div>
            );
          })}
        </div>
      )}
    </div>
  );
};

const KnowledgeSearchToolCard: React.FC<{ data: Record<string, unknown> }> = ({ data }) => {
  const { t } = useI18n();
  const hitsRaw = Array.isArray(data.items)
    ? data.items
    : Array.isArray(data.hits)
      ? data.hits
      : Array.isArray(data.results)
        ? data.results
        : [];
  const hits = hitsRaw
    .map((h) => tryParseToolObject(h))
    .filter((h): h is Record<string, unknown> => h !== null)
    .slice(0, 5);

  if (hits.length === 0) return null;

  return (
    <div
      className="aui-tool-card"
      data-testid="agent-tool-card-knowledge"
      data-aui-quote-selectable="false"
    >
      <div className="aui-tool-card-header">
        <FileSearchOutlined />
        <span>{t('agents.toolCardKnowledgeTitle', { count: hits.length })}</span>
      </div>
      <div className="aui-tool-kb-list">
        {hits.map((hit, idx) => {
          const title = readStr(hit, 'documentTitle', 'title', 'collectionName') ?? `Chunk #${idx + 1}`;
          const snippet = readStr(hit, 'content', 'snippet', 'text') ?? '';
          const score = readNum(hit, 'score', 'rrfScore', 'similarity');
          return (
            <div key={`${title}-${idx}`} className="aui-tool-kb-row">
              <div className="aui-tool-kb-head">
                <span className="aui-tool-kb-title">{title}</span>
                {score !== null && (
                  <span className="aui-tool-kb-score">
                    {t('agents.toolCardKnowledgeScore', {
                      score:
                        score > 0 && score < 0.1
                          ? score.toFixed(4)
                          : score <= 1
                            ? `${Math.round(score * 100)}%`
                            : score.toFixed(2),
                    })}
                  </span>
                )}
              </div>
              {snippet && (
                <div className="aui-tool-kb-snippet">
                  {snippet.length > 180 ? `${snippet.slice(0, 180)}…` : snippet}
                </div>
              )}
            </div>
          );
        })}
      </div>
    </div>
  );
};

const MemoryChipsToolCard: React.FC<{
  toolName: string;
  argsObj: Record<string, unknown> | null;
  resultObj: Record<string, unknown> | null;
  onOpenMemories?: () => void;
}> = ({ toolName, argsObj, resultObj, onOpenMemories }) => {
  const { t } = useI18n();
  const { message } = AntdApp.useApp();
  const [undone, setUndone] = useState(false);
  const [undoing, setUndoing] = useState(false);

  const isForget = toolName.toLowerCase() === 'forget_memory';
  const memoryId = readStr(resultObj ?? {}, 'id', 'memoryId') ?? readStr(argsObj ?? {}, 'memoryId');
  const content =
    readStr(resultObj ?? {}, 'content')
    ?? readStr(argsObj ?? {}, 'content')
    ?? '';

  const handleUndo = async () => {
    if (!memoryId || undoing) return;
    setUndoing(true);
    try {
      await agentsApi.deleteMemory(memoryId);
      setUndone(true);
      message.success(t('agents.toolCardMemoryUndoSuccess'));
    } catch (err) {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    } finally {
      setUndoing(false);
    }
  };

  return (
    <div
      className={`aui-memory-chip${undone ? ' is-undone' : ''}`}
      data-testid="agent-memory-chip"
      data-aui-quote-selectable="false"
    >
      <BookOutlined className="aui-memory-chip-icon" />
      <span className="aui-memory-chip-text">
        {isForget || undone
          ? t('agents.toolCardMemoryForgotten')
          : t('agents.toolCardMemorySaved', { content: content || '…' })}
      </span>
      <span className="aui-memory-chip-actions">
        {!isForget && !undone && memoryId && (
          <button
            type="button"
            className="aui-memory-chip-btn"
            disabled={undoing}
            data-testid="agent-memory-chip-undo"
            onClick={() => {
              void handleUndo();
            }}
          >
            <DeleteOutlined />
            <span>{t('agents.toolCardMemoryUndo')}</span>
          </button>
        )}
        {onOpenMemories && (
          <button
            type="button"
            className="aui-memory-chip-btn"
            data-testid="agent-memory-chip-manage"
            onClick={onOpenMemories}
          >
            <span>{t('agents.toolCardMemoryManage')}</span>
          </button>
        )}
      </span>
    </div>
  );
};

export const StructuredToolCard: React.FC<StructuredToolCardProps> = ({
  toolName,
  argsText,
  result,
  isError,
  onOpenMemories,
}) => {
  const argsObj = useMemo(() => tryParseToolObject(argsText), [argsText]);
  const resultObj = useMemo(() => tryParseToolObject(result), [result]);
  const lower = toolName.toLowerCase();

  if (isError) {
    return (
      <div className="aui-tool-card is-error" data-aui-quote-selectable="false">
        <div className="aui-tool-card-header">
          <CloseCircleFilled style={{ color: 'var(--aui-danger-fg)' }} />
          <span>{toolName}</span>
        </div>
        {typeof result === 'string' && <div className="aui-tool-card-empty">{result}</div>}
      </div>
    );
  }

  if (lower === 'save_memory' || lower === 'forget_memory') {
    if (!resultObj && !argsObj) return null;
    return (
      <MemoryChipsToolCard
        toolName={toolName}
        argsObj={argsObj}
        resultObj={resultObj}
        onOpenMemories={onOpenMemories}
      />
    );
  }

  if (!resultObj) return null;

  if (lower === 'get_operational_overview') {
    return <OperationalOverviewToolCard data={resultObj} />;
  }

  if (lower === 'get_log_health_summary') {
    return <LogHealthSummaryToolCard data={resultObj} />;
  }

  if (lower === 'list_alerts' || lower === 'get_alert_detail') {
    return <AlertsListToolCard data={resultObj} />;
  }

  if (isKnowledgeSearchToolName(lower)) {
    return <KnowledgeSearchToolCard data={resultObj} />;
  }

  return (
    <div className="aui-tool-card" data-aui-quote-selectable="false">
      <div className="aui-tool-card-header">
        <CheckCircleFilled style={{ color: 'var(--aui-ok-fg)' }} />
        <span>{toolName}</span>
      </div>
    </div>
  );
};
