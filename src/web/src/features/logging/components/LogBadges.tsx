import React from 'react';
import { Tag, Tooltip, Typography } from 'antd';
import { BranchesOutlined } from '@ant-design/icons';
import { useI18n } from '@/shared/i18n';
import type { CorrelationTarget } from '../types';

const METHOD_COLORS: Record<string, string> = {
  GET: 'blue',
  POST: 'green',
  PUT: 'gold',
  PATCH: 'orange',
  DELETE: 'red',
};

const CATEGORY_COLORS: Record<string, string> = {
  access: 'blue',
  operations: 'cyan',
  operation: 'cyan',
  auth: 'purple',
  exceptions: 'red',
  exception: 'red',
  data_changes: 'geekblue',
  data_change: 'geekblue',
  field_changes: 'lime',
  field_change: 'lime',
  permission_changes: 'magenta',
  permission_change: 'magenta',
  policy_hits: 'gold',
  policy_hit: 'gold',
  outbound_http: 'volcano',
  system_events: 'teal',
};

const DATA_OP_COLORS: Record<string, string> = {
  Insert: 'green',
  Update: 'blue',
  Delete: 'red',
  SoftDelete: 'orange',
  Restore: 'cyan',
};

export const HttpMethodTag: React.FC<{ method: string | null | undefined }> = ({ method }) => {
  if (!method) return <span>-</span>;
  const upper = method.toUpperCase();
  return <Tag color={METHOD_COLORS[upper] ?? 'default'}>{upper}</Tag>;
};

export const HttpStatusTag: React.FC<{ statusCode: number | null | undefined }> = ({ statusCode }) => {
  if (statusCode === null || statusCode === undefined) return <span>-</span>;
  const color =
    statusCode >= 500 ? 'red' : statusCode >= 400 ? 'orange' : statusCode >= 300 ? 'blue' : 'green';
  return <Tag color={color}>{statusCode}</Tag>;
};

export const SeverityTag: React.FC<{ severity: string | null | undefined }> = ({ severity }) => {
  if (!severity) return <span>-</span>;
  const lower = severity.toLowerCase();
  const color =
    lower === 'critical' || lower === 'error'
      ? 'red'
      : lower === 'warning' || lower === 'warn'
        ? 'orange'
        : 'blue';
  return <Tag color={color}>{severity}</Tag>;
};

export const DataOperationTag: React.FC<{ operation: string | null | undefined }> = ({ operation }) => {
  const { t } = useI18n();
  if (!operation) return <span>-</span>;
  const key = `logging.op.${operation}`;
  const label = t(key);
  return <Tag color={DATA_OP_COLORS[operation] ?? 'default'}>{label === key ? operation : label}</Tag>;
};

export const PolicyDecisionTag: React.FC<{ decision: string | null | undefined }> = ({ decision }) => {
  const { t } = useI18n();
  if (!decision) return <span>-</span>;
  const isAllow = decision.toLowerCase() === 'allow';
  return (
    <Tag color={isAllow ? 'green' : 'red'}>
      {isAllow ? t('logging.decision.allow') : t('logging.decision.deny')}
    </Tag>
  );
};

export const LogCategoryTag: React.FC<{ category: string }> = ({ category }) => {
  const { t } = useI18n();
  const key = `logging.category.${category}`;
  const label = t(key);
  return <Tag color={CATEGORY_COLORS[category] ?? 'default'}>{label === key ? category : label}</Tag>;
};

export const TraceLink: React.FC<{
  traceId: string | null | undefined;
  onCorrelate?: (target: CorrelationTarget) => void;
}> = ({ traceId, onCorrelate }) => {
  const { t } = useI18n();
  if (!traceId) return <span>-</span>;
  const shortId = traceId.length > 14 ? `${traceId.slice(0, 14)}…` : traceId;
  if (!onCorrelate) {
    return (
      <Typography.Text code copyable={{ text: traceId }}>
        {shortId}
      </Typography.Text>
    );
  }
  return (
    <Tooltip title={`${t('logging.openCorrelation')}: ${traceId}`}>
      <Typography.Link
        onClick={() => onCorrelate({ traceId })}
        style={{ fontFamily: 'monospace', fontSize: 12 }}
      >
        <BranchesOutlined style={{ marginRight: 4 }} />
        {shortId}
      </Typography.Link>
    </Tooltip>
  );
};

export const ClientEndpointCell: React.FC<{
  clientIp: string | null | undefined;
  ipLocation?: string | null;
  browser?: string | null;
  operatingSystem?: string | null;
  deviceType?: string | null;
  onCorrelate?: (target: CorrelationTarget) => void;
}> = ({ clientIp, ipLocation, browser, operatingSystem, deviceType, onCorrelate }) => {
  const deviceParts = [browser, operatingSystem, deviceType].filter(Boolean);
  return (
    <div style={{ lineHeight: 1.4 }}>
      <div>
        {clientIp ? (
          onCorrelate ? (
            <Typography.Link
              onClick={() => onCorrelate({ clientIp })}
              style={{ fontFamily: 'monospace', fontSize: 12 }}
            >
              {clientIp}
            </Typography.Link>
          ) : (
            <Typography.Text code>{clientIp}</Typography.Text>
          )
        ) : (
          '-'
        )}
        {ipLocation ? (
          <Typography.Text type="secondary" style={{ marginLeft: 6, fontSize: 12 }}>
            {ipLocation}
          </Typography.Text>
        ) : null}
      </div>
      {deviceParts.length > 0 ? (
        <Typography.Text type="secondary" style={{ fontSize: 12 }}>
          {deviceParts.join(' · ')}
        </Typography.Text>
      ) : null}
    </div>
  );
};

function formatPrettyJson(raw: unknown): string {
  if (raw === null || raw === undefined) return '';
  if (typeof raw === 'string') {
    const trimmed = raw.trim();
    if (!trimmed) return '';
    try {
      return JSON.stringify(JSON.parse(trimmed), null, 2);
    } catch {
      return raw;
    }
  }
  try {
    return JSON.stringify(raw, null, 2);
  } catch {
    return String(raw);
  }
}

export const JsonCodeBlock: React.FC<{ value: unknown; maxHeight?: number }> = ({
  value,
  maxHeight = 280,
}) => {
  const formatted = formatPrettyJson(value);
  if (!formatted) return <Typography.Text type="secondary">-</Typography.Text>;
  return (
    <pre
      style={{
        margin: 0,
        padding: 12,
        borderRadius: 6,
        background: 'rgba(127, 127, 127, 0.08)',
        border: '1px solid rgba(127, 127, 127, 0.18)',
        fontSize: 12,
        lineHeight: 1.5,
        maxHeight,
        overflow: 'auto',
        whiteSpace: 'pre-wrap',
        wordBreak: 'break-word',
        fontFamily: 'ui-monospace, SFMono-Regular, Menlo, Monaco, Consolas, monospace',
      }}
    >
      {formatted}
    </pre>
  );
};
