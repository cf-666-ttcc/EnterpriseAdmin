import React, { useMemo, useState } from 'react';
import { Popconfirm, Popover, Space, Tag, Tooltip, Typography } from 'antd';
import {
  ApiOutlined,
  BarChartOutlined,
  BookOutlined,
  ClusterOutlined,
  CompressOutlined,
  DeleteOutlined,
  EditOutlined,
  LoadingOutlined,
  MenuFoldOutlined,
  PlusOutlined,
  ReloadOutlined,
  RobotOutlined,
  SafetyCertificateOutlined,
  SearchOutlined,
  ToolOutlined,
} from '@ant-design/icons';
import dayjs from 'dayjs';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { useI18n } from '@/shared/i18n';
import { renderMenuIcon } from '@/shared/utils/iconRegistry';
import type {
  AgentCatalogItemDto,
  AgentCatalogResponseDto,
  AgentSessionSummaryDto,
} from '../types';

interface AgentSessionSidebarProps {
  catalog: AgentCatalogResponseDto | undefined;
  sessions: AgentSessionSummaryDto[];
  loading: boolean;
  activeSessionId: string | null;
  isStreaming: boolean;
  canCreateSession: boolean;
  creatingSession: boolean;
  onSelectSession: (sessionId: string) => void;
  onNewSession: () => void;
  onRenameSession: (session: AgentSessionSummaryDto) => void;
  onDeleteSession: (sessionId: string) => void;
  onOpenUsage: () => void;
  onOpenTools: () => void;
  onRefresh: () => void;
  onCollapseSidebar?: () => void;
  formatPinnedProviderName: (
    providerNameSnapshot: string | null,
    providerTypeSnapshot: string | null,
    providerSource: string,
  ) => string;
}

export const AgentSessionSidebar: React.FC<AgentSessionSidebarProps> = ({
  catalog,
  sessions,
  loading,
  activeSessionId,
  isStreaming,
  canCreateSession,
  creatingSession,
  onSelectSession,
  onNewSession,
  onRenameSession,
  onDeleteSession,
  onOpenUsage,
  onOpenTools,
  onRefresh,
  onCollapseSidebar,
  formatPinnedProviderName,
}) => {
  const { t } = useI18n();
  const { formatDateTime } = useDisplayFormat();
  const [keyword, setKeyword] = useState('');

  const agentByName = useMemo(() => {
    const map = new Map<string, AgentCatalogItemDto>();
    for (const agent of catalog?.agents ?? []) {
      map.set(agent.name, agent);
    }
    return map;
  }, [catalog?.agents]);

  const showRoleBadges = (catalog?.agents.length ?? 0) > 1;

  const filteredSessions = useMemo(() => {
    const q = keyword.trim().toLowerCase();
    if (!q) return sessions;
    return sessions.filter((s) => {
      const agent = agentByName.get(s.agentName);
      return (
        s.title.toLowerCase().includes(q)
        || (s.modelSnapshot ?? '').toLowerCase().includes(q)
        || (s.providerNameSnapshot ?? '').toLowerCase().includes(q)
        || s.agentName.toLowerCase().includes(q)
        || (agent?.displayName ?? '').toLowerCase().includes(q)
      );
    });
  }, [agentByName, keyword, sessions]);

  const groupedSessions = useMemo(() => {
    const now = dayjs();
    const startOfToday = now.startOf('day');
    const startOfLast7Days = startOfToday.subtract(7, 'day');

    const today: AgentSessionSummaryDto[] = [];
    const last7Days: AgentSessionSummaryDto[] = [];
    const older: AgentSessionSummaryDto[] = [];

    for (const session of filteredSessions) {
      const ts = dayjs(session.updatedAtUtc);
      if (!ts.isBefore(startOfToday)) {
        today.push(session);
      } else if (!ts.isBefore(startOfLast7Days)) {
        last7Days.push(session);
      } else {
        older.push(session);
      }
    }

    const groups: { key: string; label: string; items: AgentSessionSummaryDto[] }[] = [];
    if (today.length > 0) {
      groups.push({ key: 'today', label: t('agents.sessionsGroupToday'), items: today });
    }
    if (last7Days.length > 0) {
      groups.push({ key: 'last7', label: t('agents.sessionsGroupLast7Days'), items: last7Days });
    }
    if (older.length > 0) {
      groups.push({ key: 'older', label: t('agents.sessionsGroupOlder'), items: older });
    }
    return groups;
  }, [filteredSessions, t]);

  const isDbProviderMode = catalog?.providerSource === 'db';
  const enabledProviderCount = catalog?.providers.length ?? 0;

  const runtimePopoverContent = catalog ? (
    <Space orientation="vertical" size={6} style={{ maxWidth: 280 }}>
      <Typography.Text strong style={{ fontSize: 12 }}>
        {t('agents.runtimeStatusPopoverTitle')}
      </Typography.Text>
      <Space wrap size={4}>
        <Tag color={catalog.isConfigured ? 'success' : 'warning'} icon={<RobotOutlined />}>
          {catalog.isConfigured
            ? t('agents.providerReady', {
                provider: catalog.defaultProviderName ?? catalog.provider,
                model: catalog.model,
              })
            : t('agents.providerNotReadyTitle')}
        </Tag>
        <Tag color={isDbProviderMode ? 'geekblue' : 'default'} icon={<ApiOutlined />}>
          {isDbProviderMode
            ? t('agents.providerSourceDbBadge', { count: enabledProviderCount })
            : t('agents.providerSourceEnvBadge')}
        </Tag>
        {catalog.endpointHost && (
          <Tag>{t('agents.providerEndpointLabel', { host: catalog.endpointHost })}</Tag>
        )}
        <Tag
          color={catalog.requireApprovalForWriteTools ? 'blue' : 'default'}
          icon={<SafetyCertificateOutlined />}
        >
          {catalog.requireApprovalForWriteTools
            ? t('agents.hitlEnabledBadge')
            : t('agents.hitlDisabledBadge')}
        </Tag>
        {catalog.contextCompactionEnabled && (
          <Tag color="cyan" icon={<CompressOutlined />}>
            {t('agents.compactionEnabledBadge', {
              budget: catalog.compactionTokenBudget.toLocaleString(),
            })}
          </Tag>
        )}
        {catalog.enabledMcpServerCount > 0 && (
          <Tag color="purple" icon={<ClusterOutlined />}>
            {t('agents.mcpEnabledCountBadge', { count: catalog.enabledMcpServerCount })}
          </Tag>
        )}
        {catalog.enabledSkillCount > 0 && (
          <Tag color="gold" icon={<BookOutlined />}>
            {t('agents.skillsEnabledCountBadge', { count: catalog.enabledSkillCount })}
          </Tag>
        )}
        {catalog.outputRedactionEnabled && (
          <Tag color="green" icon={<SafetyCertificateOutlined />}>
            {t('agents.redactionEnabledBadge')}
          </Tag>
        )}
      </Space>
    </Space>
  ) : null;

  const renderSessionItem = (session: AgentSessionSummaryDto) => {
    const isActive = session.id === activeSessionId;
    const matchedAgent = agentByName.get(session.agentName);
    const pinnedProvider = formatPinnedProviderName(
      session.providerNameSnapshot,
      session.providerTypeSnapshot,
      session.providerSource,
    );

    return (
      <div
        key={session.id}
        role="button"
        tabIndex={0}
        className={`agent-wb-session-item${isActive ? ' is-active' : ''}`}
        onClick={() => {
          if (!isStreaming) {
            onSelectSession(session.id);
          }
        }}
        onKeyDown={(e) => {
          if (!isStreaming && (e.key === 'Enter' || e.key === ' ')) {
            e.preventDefault();
            onSelectSession(session.id);
          }
        }}
      >
        <div className="agent-wb-session-item-top">
          <span className="agent-wb-session-title" title={session.title}>
            {session.title}
          </span>
          <div
            className="agent-wb-session-actions"
            onClick={(e) => e.stopPropagation()}
          >
            <button
              type="button"
              className="aui-icon-btn"
              aria-label={t('agents.actionRename')}
              disabled={isStreaming}
              onClick={() => onRenameSession(session)}
            >
              <EditOutlined />
            </button>
            <Popconfirm
              title={t('agents.sessionDeleteConfirm')}
              okText={t('agents.actionDelete')}
              cancelText={t('agents.actionCancel')}
              onConfirm={() => onDeleteSession(session.id)}
            >
              <button
                type="button"
                className="aui-icon-btn is-danger"
                aria-label={t('agents.actionDelete')}
                disabled={isStreaming}
              >
                <DeleteOutlined />
              </button>
            </Popconfirm>
          </div>
        </div>

        <div className="agent-wb-session-meta">
          <span className="agent-wb-session-model">
            {t('agents.sessionPinnedCompact', {
              provider: pinnedProvider,
              model: session.modelSnapshot ?? '-',
            })}
          </span>
          {(showRoleBadges || !matchedAgent || session.hasPendingApproval || !session.isProviderAvailable || session.isAgentAvailable === false) && (
            <span style={{ display: 'inline-flex', gap: 4, flexShrink: 0, alignItems: 'center' }}>
              {(showRoleBadges || !matchedAgent) && (
                <span className="agent-wb-session-role-badge" title={matchedAgent?.displayName ?? session.agentName}>
                  {renderMenuIcon(matchedAgent?.icon) ?? <RobotOutlined />}
                  <span>{matchedAgent?.displayName ?? session.agentName}</span>
                </span>
              )}
              {session.isAgentAvailable === false && (
                <span className="aui-mini-badge">{t('agents.definitionsStatusDisabled')}</span>
              )}
              {!session.isProviderAvailable && (
                <span className="aui-mini-badge">{t('agents.sessionReadOnlyTag')}</span>
              )}
              {session.hasPendingApproval && (
                <span className="aui-mini-badge">
                  {t('agents.sessionPendingApprovalTag')}
                </span>
              )}
            </span>
          )}
        </div>

        <div className="agent-wb-session-meta">
          <span>{t('agents.messageCount', { count: session.messageCount })}</span>
          <span>{formatDateTime(session.updatedAtUtc)}</span>
        </div>
      </div>
    );
  };

  return (
    <aside className="agent-wb-sidebar">
      <div className="agent-wb-sidebar-top">
        <div className="agent-wb-brand-row">
          <span className="agent-wb-brand-title">
            <RobotOutlined />
            <span>{t('agents.workbenchTitle')}</span>
          </span>

          <span style={{ display: 'inline-flex', alignItems: 'center', gap: 4 }}>
            {catalog && (
              <Popover content={runtimePopoverContent} trigger="hover" placement="bottomLeft">
                <span className="agent-wb-status-pill" data-testid="agent-runtime-status-pill">
                  <span
                    className={`agent-wb-status-dot ${catalog.isConfigured ? 'is-ready' : 'is-warn'}`}
                  />
                  <span>
                    {catalog.isConfigured
                      ? t('agents.runtimeStatusReadyShort')
                      : t('agents.runtimeStatusNotReadyShort')}
                  </span>
                </span>
              </Popover>
            )}
            {onCollapseSidebar && (
              <Tooltip title={t('agents.sidebarCollapse')}>
                <button
                  type="button"
                  className="aui-icon-btn"
                  aria-label={t('agents.sidebarCollapse')}
                  data-testid="agent-sidebar-collapse-btn"
                  onClick={onCollapseSidebar}
                >
                  <MenuFoldOutlined />
                </button>
              </Tooltip>
            )}
          </span>
        </div>

        <button
          type="button"
          className="aui-new-thread-btn"
          data-testid="agent-new-session-btn"
          disabled={isStreaming || !canCreateSession || creatingSession}
          onClick={onNewSession}
        >
          {creatingSession ? <LoadingOutlined spin /> : <PlusOutlined />}
          <span>{t('agents.actionNewSession')}</span>
        </button>

        <div className="aui-sidebar-search-wrap">
          <SearchOutlined className="aui-sidebar-search-icon" />
          <input
            type="search"
            className="aui-sidebar-search"
            value={keyword}
            onChange={(e) => setKeyword(e.target.value)}
            placeholder={t('agents.sessionsSearchPlaceholder')}
            aria-label={t('agents.sessionsSearchPlaceholder')}
          />
        </div>
      </div>

      <div className="agent-wb-sidebar-list">
        {loading ? (
          <div style={{ display: 'flex', flexDirection: 'column', gap: 8, padding: '8px 4px' }}>
            <div className="aui-skeleton-bar" style={{ height: 46, borderRadius: 9 }} />
            <div className="aui-skeleton-bar" style={{ height: 46, borderRadius: 9 }} />
            <div className="aui-skeleton-bar" style={{ height: 46, borderRadius: 9 }} />
          </div>
        ) : filteredSessions.length === 0 ? (
          <div
            style={{
              padding: '32px 12px',
              textAlign: 'center',
              fontSize: 12.5,
              color: 'var(--aui-fg-muted)',
            }}
          >
            {t('agents.sessionsEmpty')}
          </div>
        ) : groupedSessions.length === 1 ? (
          groupedSessions[0]!.items.map(renderSessionItem)
        ) : (
          groupedSessions.map((group) => (
            <React.Fragment key={group.key}>
              <div className="agent-wb-session-group-label">{group.label}</div>
              {group.items.map(renderSessionItem)}
            </React.Fragment>
          ))
        )}
      </div>

      <div className="agent-wb-sidebar-footer">
        <div style={{ display: 'inline-flex', alignItems: 'center', gap: 2 }}>
          <button
            type="button"
            className="aui-ghost-btn"
            data-testid="agent-usage-btn"
            onClick={onOpenUsage}
          >
            <BarChartOutlined />
            <span>{t('agents.actionViewUsage')}</span>
          </button>
          <button
            type="button"
            className="aui-ghost-btn"
            onClick={onOpenTools}
          >
            <ToolOutlined />
            <span>{t('agents.actionViewToolsShort')}</span>
          </button>
        </div>
        <Tooltip title={t('agents.actionRefresh')}>
          <button
            type="button"
            className="aui-icon-btn"
            aria-label={t('agents.actionRefresh')}
            onClick={onRefresh}
          >
            <ReloadOutlined />
          </button>
        </Tooltip>
      </div>
    </aside>
  );
};
