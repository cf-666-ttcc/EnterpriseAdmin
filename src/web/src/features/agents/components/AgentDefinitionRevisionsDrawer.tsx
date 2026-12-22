import React, { useMemo, useState } from 'react';
import {
  Button,
  Descriptions,
  Drawer,
  Empty,
  Popconfirm,
  Select,
  Space,
  Spin,
  Tag,
  Typography,
} from 'antd';
import { HistoryOutlined, RollbackOutlined } from '@ant-design/icons';
import { useQuery } from '@tanstack/react-query';
import dayjs from 'dayjs';
import { useI18n } from '@/shared/i18n';
import { agentsApi } from '../api';
import { agentsKeys } from '../api/queryKeys';
import type { AgentDefinitionSummaryDto } from '../types';

const { Text } = Typography;

interface DiffLine {
  kind: 'same' | 'added' | 'removed';
  text: string;
}

function computeLineDiff(beforeText: string, afterText: string): DiffLine[] {
  const a = beforeText.split(/\r?\n/);
  const b = afterText.split(/\r?\n/);
  const result: DiffLine[] = [];
  let i = 0;
  let j = 0;

  while (i < a.length || j < b.length) {
    if (i < a.length && j < b.length && a[i] === b[j]) {
      result.push({ kind: 'same', text: a[i] ?? '' });
      i += 1;
      j += 1;
      continue;
    }

    const nextAInB = i < a.length ? b.indexOf(a[i]!, j + 1) : -1;
    const nextBInA = j < b.length ? a.indexOf(b[j]!, i + 1) : -1;

    if (nextAInB !== -1 && (nextBInA === -1 || nextAInB - j <= nextBInA - i)) {
      while (j < nextAInB) {
        result.push({ kind: 'added', text: b[j] ?? '' });
        j += 1;
      }
    } else if (nextBInA !== -1) {
      while (i < nextBInA) {
        result.push({ kind: 'removed', text: a[i] ?? '' });
        i += 1;
      }
    } else {
      if (i < a.length) {
        result.push({ kind: 'removed', text: a[i] ?? '' });
        i += 1;
      }
      if (j < b.length) {
        result.push({ kind: 'added', text: b[j] ?? '' });
        j += 1;
      }
    }
  }

  return result;
}

interface AgentDefinitionRevisionsDrawerProps {
  target: AgentDefinitionSummaryDto | null;
  rollingBack: boolean;
  onClose: () => void;
  onRollback: (id: string, targetVersion: number, rowVersion: string) => Promise<void>;
}

export const AgentDefinitionRevisionsDrawer: React.FC<AgentDefinitionRevisionsDrawerProps> = ({
  target,
  rollingBack,
  onClose,
  onRollback,
}) => {
  const { t } = useI18n();
  const [selectedVersion, setSelectedVersion] = useState<number | null>(null);

  const revisionsQuery = useQuery({
    queryKey: agentsKeys.definitionRevisions(target?.id ?? ''),
    queryFn: ({ signal }) => agentsApi.listDefinitionRevisions(target!.id, signal),
    enabled: Boolean(target),
  });

  const revisions = useMemo(() => revisionsQuery.data ?? [], [revisionsQuery.data]);
  const latestRevision = revisions[0] ?? null;

  const activeRevision = useMemo(() => {
    if (revisions.length === 0) return null;
    if (selectedVersion != null) {
      const matched = revisions.find((r) => r.version === selectedVersion);
      if (matched) return matched;
    }
    return revisions.length > 1 ? revisions[1] : revisions[0];
  }, [revisions, selectedVersion]);

  const promptDiff = useMemo(() => {
    if (!activeRevision || !latestRevision) return [];
    return computeLineDiff(
      activeRevision.snapshot.systemInstructions,
      latestRevision.snapshot.systemInstructions,
    );
  }, [activeRevision, latestRevision]);

  return (
    <Drawer
      title={
        <Space>
          <HistoryOutlined />
          <span>
            {target
              ? `${t('agents.definitionsRevisionsTitle')} · ${target.displayName}`
              : t('agents.definitionsRevisionsTitle')}
          </span>
        </Space>
      }
      open={Boolean(target)}
      size="large"
      destroyOnHidden
      onClose={() => {
        setSelectedVersion(null);
        onClose();
      }}
    >
      {revisionsQuery.isLoading ? (
        <div style={{ textAlign: 'center', padding: 40 }}>
          <Spin />
        </div>
      ) : revisions.length === 0 ? (
        <Empty description={t('agents.definitionsRevisionsEmpty')} />
      ) : (
        <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
          <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 12, flexWrap: 'wrap' }}>
            <Space>
              <Text strong>{t('agents.definitionsRevisionsSelectLabel')}</Text>
              <Select
                style={{ minWidth: 260 }}
                value={activeRevision?.version}
                onChange={(val) => setSelectedVersion(val)}
                options={revisions.map((r) => ({
                  value: r.version,
                  label: `v${r.version} · ${r.changeSummary} (${dayjs(r.createdAtUtc).format('MM-DD HH:mm')})`,
                }))}
              />
            </Space>

            {target && activeRevision && activeRevision.version !== target.currentVersion && (
              <Popconfirm
                title={t('agents.definitionsRollbackConfirm', { version: activeRevision.version })}
                onConfirm={() => {
                  void onRollback(target.id, activeRevision.version, target.rowVersion);
                }}
              >
                <Button
                  type="primary"
                  icon={<RollbackOutlined />}
                  loading={rollingBack}
                  data-testid="agent-definition-rollback-btn"
                >
                  {t('agents.definitionsActionRollback', { version: activeRevision.version })}
                </Button>
              </Popconfirm>
            )}
          </div>

          {activeRevision && (
            <Descriptions size="small" bordered column={2}>
              <Descriptions.Item label={t('agents.definitionsColVersion')}>
                <Tag color="blue">v{activeRevision.version}</Tag>
                {activeRevision.version === target?.currentVersion && (
                  <Tag color="green">{t('agents.definitionsCurrentTag')}</Tag>
                )}
              </Descriptions.Item>
              <Descriptions.Item label={t('agents.definitionsRevisionOperator')}>
                {activeRevision.operatorName ?? t('agents.definitionsSystemOperator')}
              </Descriptions.Item>
              <Descriptions.Item label={t('agents.definitionsRevisionSummary')} span={2}>
                {activeRevision.changeSummary}
              </Descriptions.Item>
              <Descriptions.Item label={t('agents.definitionsFieldBuiltinMode')}>
                {activeRevision.snapshot.builtinToolMode} ({activeRevision.snapshot.allowedBuiltinTools.length})
              </Descriptions.Item>
              <Descriptions.Item label={t('agents.definitionsFieldSubAgents')}>
                {activeRevision.snapshot.subAgentSlugs.length > 0
                  ? activeRevision.snapshot.subAgentSlugs.join(', ')
                  : '-'}
              </Descriptions.Item>
            </Descriptions>
          )}

          {activeRevision && latestRevision && (
            <div>
              <div style={{ fontWeight: 600, fontSize: 13, marginBottom: 8 }}>
                {activeRevision.version === latestRevision.version
                  ? t('agents.definitionsPromptSnapshotTitle', { version: activeRevision.version })
                  : t('agents.definitionsPromptDiffTitle', {
                      from: activeRevision.version,
                      to: latestRevision.version,
                    })}
              </div>
              <pre
                style={{
                  margin: 0,
                  padding: 12,
                  borderRadius: 8,
                  border: '1px solid rgba(120,120,128,0.22)',
                  maxHeight: 380,
                  overflow: 'auto',
                  fontSize: 12,
                  lineHeight: 1.55,
                  whiteSpace: 'pre-wrap',
                  wordBreak: 'break-word',
                }}
                data-testid="agent-definition-diff-viewer"
              >
                {promptDiff.map((line, idx) => {
                  const prefix = line.kind === 'added' ? '+ ' : line.kind === 'removed' ? '- ' : '  ';
                  const bg =
                    line.kind === 'added'
                      ? 'rgba(34, 197, 94, 0.14)'
                      : line.kind === 'removed'
                        ? 'rgba(239, 68, 68, 0.14)'
                        : 'transparent';
                  return (
                    <div key={idx} style={{ background: bg, paddingInline: 4 }}>
                      {prefix}
                      {line.text}
                    </div>
                  );
                })}
              </pre>
            </div>
          )}
        </Space>
      )}
    </Drawer>
  );
};
