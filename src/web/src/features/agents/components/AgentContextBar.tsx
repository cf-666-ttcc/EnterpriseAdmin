import React, { useMemo } from 'react';
import { useAuiState } from '@assistant-ui/react';
import { Space, Tooltip } from 'antd';
import {
  ApiOutlined,
  BookOutlined,
  CompressOutlined,
  MenuUnfoldOutlined,
  OrderedListOutlined,
  SearchOutlined,
} from '@ant-design/icons';
import { useI18n } from '@/shared/i18n';
import type {
  AgentSessionDetailDto,
  AgentTodoItemDto,
} from '../types';

interface AgentContextBarProps {
  detail: AgentSessionDetailDto | undefined;
  agentDisplayName: string | undefined;
  todos: AgentTodoItemDto[];
  todosExpanded: boolean;
  onToggleTodos: () => void;
  onOpenMemories?: () => void;
  onOpenSearch?: () => void;
  sidebarCollapsed?: boolean;
  onExpandSidebar?: () => void;
  formatPinnedProviderName: (
    providerNameSnapshot: string | null,
    providerTypeSnapshot: string | null,
    providerSource: string,
  ) => string;
}

export const AgentContextBar: React.FC<AgentContextBarProps> = ({
  detail,
  agentDisplayName,
  todos,
  todosExpanded,
  onToggleTodos,
  onOpenMemories,
  onOpenSearch,
  sidebarCollapsed,
  onExpandSidebar,
  formatPinnedProviderName,
}) => {
  const { t } = useI18n();
  // Read-only mirror of the model registered by the composer's AgentModelSwitcher
  // via `aui.modelContext.register(...)` (assistant-ui read/write separation pattern).
  const registeredModelName = useAuiState((s) => s.modelContext.modelName);

  const contextUsage = useMemo(() => {
    if (!detail) return null;

    let latestInput = 0;
    let latestOutput = 0;
    let hasMessageUsage = false;
    let totalInput = 0;
    let totalOutput = 0;

    for (const msg of detail.messages) {
      if (msg.role !== 'assistant') continue;
      if (msg.inputTokens != null || msg.outputTokens != null) {
        latestInput = msg.inputTokens ?? 0;
        latestOutput = msg.outputTokens ?? 0;
        totalInput += latestInput;
        totalOutput += latestOutput;
        hasMessageUsage = true;
      }
    }

    // Align with agent-framework UsageMeter.LastContextTokens:
    // use the last single LLM call's input tokens (not cumulative multi-tool billed sum).
    const hasLastContext = detail.lastContextTokens != null;
    const hasUsage = hasLastContext || hasMessageUsage;
    const used = hasLastContext ? detail.lastContextTokens! : latestInput;
    const budget = detail.effectiveCompactionTokenBudget;
    const toolEvictionThreshold = Math.max(1000, Math.round(budget * 0.5));
    const summarizeThreshold = Math.max(toolEvictionThreshold, Math.round(budget * 0.65));
    const truncationThreshold = Math.max(summarizeThreshold, Math.round(budget * 0.8));
    const percent = budget > 0 ? Math.min(100, Math.round((used / budget) * 100)) : 0;
    const fillColor =
      percent >= 80
        ? 'var(--aui-danger-fg)'
        : percent >= 65
          ? 'var(--aui-warn-fg)'
          : 'var(--aui-fg)';

    return {
      hasUsage,
      latestInput,
      latestOutput,
      totalInput,
      totalOutput,
      used,
      budget,
      toolEvictionThreshold,
      summarizeThreshold,
      truncationThreshold,
      windowTokens: detail.contextWindowTokens,
      percent,
      fillColor,
    };
  }, [detail]);

  const completedTodos = todos.filter((item) => item.isComplete).length;

  const fallbackModelLabel = detail
    ? t('agents.sessionPinnedCompact', {
        provider: formatPinnedProviderName(
          detail.providerNameSnapshot,
          detail.providerTypeSnapshot,
          detail.providerSource,
        ),
        model: detail.modelSnapshot ?? '-',
      })
    : null;

  const displayedModelLabel = registeredModelName ?? fallbackModelLabel;
  const isProviderAvailable = detail ? detail.isProviderAvailable : true;

  return (
    <header className="agent-wb-thread-header">
      <div className="agent-wb-thread-title-group">
        {sidebarCollapsed && onExpandSidebar && (
          <Tooltip title={t('agents.sidebarExpand')}>
            <button
              type="button"
              className="aui-icon-btn"
              aria-label={t('agents.sidebarExpand')}
              data-testid="agent-sidebar-expand-btn"
              onClick={onExpandSidebar}
            >
              <MenuUnfoldOutlined />
            </button>
          </Tooltip>
        )}
        <span className="agent-wb-thread-title" title={detail?.title ?? t('agents.sessionDefaultTitle')}>
          {detail?.title ?? t('agents.sessionDefaultTitle')}
        </span>
        {agentDisplayName && (
          <span className="agent-wb-role-chip">{agentDisplayName}</span>
        )}
      </div>

      {(displayedModelLabel || contextUsage || todos.length > 0 || onOpenMemories || onOpenSearch) && (
        <div className="agent-wb-header-meta">
          {onOpenSearch && (
            <Tooltip title={t('agents.searchOpenBtn')}>
              <button
                type="button"
                className="aui-icon-btn"
                aria-label={t('agents.searchOpenBtn')}
                data-testid="agent-search-open-btn"
                onClick={onOpenSearch}
              >
                <SearchOutlined />
              </button>
            </Tooltip>
          )}
          {onOpenMemories && (
            <button
              type="button"
              className="agent-wb-meta-pill is-clickable"
              data-testid="agent-memories-open-btn"
              onClick={onOpenMemories}
            >
              <BookOutlined />
              <span>{t('agents.memoriesActionOpen')}</span>
            </button>
          )}
          {displayedModelLabel && !isProviderAvailable && (
            <span
              className="agent-wb-meta-pill is-warning"
              data-testid="agent-session-pinned-tag"
              title={
                detail?.endpointHostSnapshot
                  ? t('agents.providerEndpointLabel', { host: detail.endpointHostSnapshot })
                  : displayedModelLabel
              }
            >
              <ApiOutlined />
              <span className="aui-model-trigger-text">{displayedModelLabel}</span>
            </span>
          )}

          {contextUsage && (
            <Tooltip
              title={
                <Space orientation="vertical" size={2}>
                  <span>
                    {contextUsage.hasUsage
                      ? t('agents.sessionContextTooltipLatest', {
                          used: contextUsage.used.toLocaleString(),
                          budget: contextUsage.budget.toLocaleString(),
                        })
                      : t('agents.sessionContextTooltipNoUsage')}
                  </span>
                  {contextUsage.windowTokens != null && (
                    <span>
                      {t('agents.sessionContextBudgetWithWindowTag', {
                        window: contextUsage.windowTokens.toLocaleString(),
                        budget: contextUsage.budget.toLocaleString(),
                      })}
                    </span>
                  )}
                  <span>
                    {t('agents.sessionContextTooltipThreshold', {
                      tool: contextUsage.toolEvictionThreshold.toLocaleString(),
                      summarize: contextUsage.summarizeThreshold.toLocaleString(),
                      truncate: contextUsage.truncationThreshold.toLocaleString(),
                    })}
                  </span>
                  <span>
                    {t('agents.sessionContextTooltipCumulative', {
                      input: contextUsage.totalInput.toLocaleString(),
                      output: contextUsage.totalOutput.toLocaleString(),
                    })}
                  </span>
                </Space>
              }
            >
              <div className="agent-wb-context-meter" data-testid="agent-session-context-bar">
                <CompressOutlined style={{ color: contextUsage.fillColor }} />
                <div className="aui-progress-track">
                  <div
                    className="aui-progress-fill"
                    style={{
                      width: `${contextUsage.percent}%`,
                      backgroundColor: contextUsage.fillColor,
                    }}
                  />
                </div>
                <span>
                  {t('agents.sessionContextBarUsage', {
                    used: contextUsage.used.toLocaleString(),
                    budget: contextUsage.budget.toLocaleString(),
                    percent: contextUsage.percent,
                  })}
                </span>
              </div>
            </Tooltip>
          )}

          {todos.length > 0 && (
            <button
              type="button"
              className="agent-wb-meta-pill is-clickable"
              aria-expanded={todosExpanded}
              data-testid="agent-todo-toggle-btn"
              onClick={onToggleTodos}
            >
              <OrderedListOutlined />
              <span>
                {t('agents.todosCompactBadge', {
                  completed: completedTodos,
                  total: todos.length,
                })}
              </span>
            </button>
          )}
        </div>
      )}
    </header>
  );
};
