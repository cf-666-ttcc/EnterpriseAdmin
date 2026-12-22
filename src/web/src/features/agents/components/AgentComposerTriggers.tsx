import React, { useMemo } from 'react';
import {
  ComposerPrimitive,
  unstable_useMentionAdapter,
  unstable_useSlashCommandAdapter,
  type Unstable_Mention,
  type Unstable_SlashCommand,
} from '@assistant-ui/react';
import {
  BarChartOutlined,
  BookOutlined,
  CompassOutlined,
  DownloadOutlined,
  EnvironmentOutlined,
  PlusOutlined,
  RobotOutlined,
  ThunderboltOutlined,
  ToolOutlined,
} from '@ant-design/icons';
import { useI18n } from '@/shared/i18n';
import type {
  AgentCatalogItemDto,
  AgentOperatingMode,
  AgentPageContextDto,
  AgentToolInfoDto,
} from '../types';

export interface AgentSlashSkillSummary {
  slug: string;
  name: string;
  description: string;
}

export interface AgentSlashCommandHandlers {
  onSwitchMode?: (mode: AgentOperatingMode) => void;
  onNewSession?: () => void;
  onOpenTools?: () => void;
  onOpenMemories?: () => void;
  onOpenUsage?: () => void;
  onExportConversation?: () => void;
  onInsertPrompt?: (prompt: string) => void;
}

interface AgentComposerTriggersProps {
  disabled: boolean;
  isStreaming: boolean;
  availableTools?: AgentToolInfoDto[];
  availableAgents?: AgentCatalogItemDto[];
  availableSkills?: AgentSlashSkillSummary[];
  pageContext?: AgentPageContextDto | null;
  slashHandlers?: AgentSlashCommandHandlers;
}

const PLAIN_AT_DIRECTIVE_FORMATTER = {
  serialize: (item: { id: string; type: string; label: string }) => `@${item.id} `,
  parse: (text: string) => [{ kind: 'text' as const, text }],
};

function renderCommandIcon(iconKey?: string): React.ReactNode {
  switch (iconKey) {
    case 'plan':
      return <CompassOutlined />;
    case 'execute':
      return <ThunderboltOutlined />;
    case 'new':
      return <PlusOutlined />;
    case 'tools':
      return <ToolOutlined />;
    case 'memories':
      return <BookOutlined />;
    case 'usage':
      return <BarChartOutlined />;
    case 'export':
      return <DownloadOutlined />;
    case 'agent':
      return <RobotOutlined />;
    case 'context':
      return <EnvironmentOutlined />;
    default:
      return <ThunderboltOutlined />;
  }
}

const TriggerPopoverHeader: React.FC<{ title: string }> = ({ title }) => {
  const { open } = ComposerPrimitive.unstable_useTriggerPopoverScopeContext();
  if (!open) return null;
  return <div className="aui-trigger-popover-header">{title}</div>;
};

export const AgentComposerTriggers: React.FC<AgentComposerTriggersProps> = ({
  disabled,
  isStreaming,
  availableTools = [],
  availableAgents = [],
  availableSkills = [],
  pageContext,
  slashHandlers,
}) => {
  const { t } = useI18n();

  const slashCommands = useMemo<Unstable_SlashCommand[]>(() => {
    if (disabled) return [];
    const list: Unstable_SlashCommand[] = [];

    if (slashHandlers?.onSwitchMode && !isStreaming) {
      list.push(
        {
          id: 'plan',
          description: t('agents.slashPlanDesc'),
          icon: 'plan',
          execute: () => slashHandlers.onSwitchMode?.('plan'),
        },
        {
          id: 'execute',
          description: t('agents.slashExecuteDesc'),
          icon: 'execute',
          execute: () => slashHandlers.onSwitchMode?.('execute'),
        },
      );
    }

    if (slashHandlers?.onNewSession && !isStreaming) {
      list.push({
        id: 'new',
        description: t('agents.slashNewDesc'),
        icon: 'new',
        execute: () => slashHandlers.onNewSession?.(),
      });
    }

    if (slashHandlers?.onOpenTools) {
      list.push({
        id: 'tools',
        description: t('agents.slashToolsDesc'),
        icon: 'tools',
        execute: () => slashHandlers.onOpenTools?.(),
      });
    }

    if (slashHandlers?.onOpenMemories) {
      list.push({
        id: 'memories',
        description: t('agents.slashMemoriesDesc'),
        icon: 'memories',
        execute: () => slashHandlers.onOpenMemories?.(),
      });
    }

    if (slashHandlers?.onOpenUsage) {
      list.push({
        id: 'usage',
        description: t('agents.slashUsageDesc'),
        icon: 'usage',
        execute: () => slashHandlers.onOpenUsage?.(),
      });
    }

    if (slashHandlers?.onExportConversation) {
      list.push({
        id: 'export',
        description: t('agents.slashExportDesc'),
        icon: 'export',
        execute: () => slashHandlers.onExportConversation?.(),
      });
    }

    if (slashHandlers?.onInsertPrompt) {
      for (const skill of availableSkills) {
        list.push({
          id: `skill:${skill.slug}`,
          label: `/${skill.slug}`,
          description: skill.description || skill.name,
          icon: 'memories',
          execute: () =>
            slashHandlers.onInsertPrompt?.(
              t('agents.slashSkillPrompt', { name: skill.name, slug: skill.slug }),
            ),
        });
      }
    }

    return list;
  }, [availableSkills, disabled, isStreaming, slashHandlers, t]);

  const mentionItems = useMemo<Unstable_Mention[]>(() => {
    if (disabled) return [];
    const items: Unstable_Mention[] = [];

    if (pageContext && (pageContext.titleHint || pageContext.entityId || pageContext.routePath)) {
      const target =
        pageContext.titleHint
        ?? (pageContext.entityType && pageContext.entityId
          ? `${pageContext.entityType}:${pageContext.entityId}`
          : pageContext.routePath ?? pageContext.moduleKey ?? 'page');
      items.push({
        id: pageContext.entityId
          ? `${pageContext.entityType ?? 'entity'}:${pageContext.entityId}`
          : (pageContext.moduleKey ?? 'current-page'),
        type: 'context',
        label: t('agents.mentionPageContextLabel', { target }),
        description: pageContext.routePath ?? undefined,
        icon: 'context',
      });
    }

    for (const tool of availableTools) {
      items.push({
        id: tool.name,
        type: 'tool',
        label: tool.name,
        description: tool.description,
        icon: 'tools',
      });
    }

    for (const agent of availableAgents) {
      items.push({
        id: agent.name,
        type: 'agent',
        label: agent.displayName,
        description: agent.description,
        icon: 'agent',
      });
    }

    return items;
  }, [availableAgents, availableTools, disabled, pageContext, t]);

  const slash = unstable_useSlashCommandAdapter({
    commands: slashCommands,
    removeOnExecute: true,
  });

  const mention = unstable_useMentionAdapter({
    items: mentionItems,
    includeModelContextTools: false,
    formatter: PLAIN_AT_DIRECTIVE_FORMATTER,
  });

  if (disabled) return null;

  return (
    <>
      {slashCommands.length > 0 && (
        <ComposerPrimitive.TriggerPopover
          char="/"
          adapter={slash.adapter}
          className="aui-trigger-popover"
          data-testid="agent-slash-popover"
        >
          <ComposerPrimitive.TriggerPopover.Action {...slash.action} />
          <TriggerPopoverHeader title={t('agents.slashGroupTitle')} />
          <ComposerPrimitive.TriggerPopoverItems className="aui-trigger-popover-list">
            {(items) =>
              items.length === 0 ? (
                <div className="aui-trigger-popover-empty">
                  {t('agents.composerTriggerEmpty')}
                </div>
              ) : (
                items.map((item, index) => (
                  <ComposerPrimitive.TriggerPopoverItem
                    key={item.id}
                    item={item}
                    index={index}
                    className="aui-trigger-popover-item"
                  >
                    <span className="aui-trigger-popover-icon">
                      {renderCommandIcon(
                        typeof item.metadata?.icon === 'string' ? item.metadata.icon : undefined,
                      )}
                    </span>
                    <span className="aui-trigger-popover-body">
                      <span className="aui-trigger-popover-label">{item.label}</span>
                      {item.description && (
                        <span className="aui-trigger-popover-desc">{item.description}</span>
                      )}
                    </span>
                  </ComposerPrimitive.TriggerPopoverItem>
                ))
              )
            }
          </ComposerPrimitive.TriggerPopoverItems>
        </ComposerPrimitive.TriggerPopover>
      )}

      {mentionItems.length > 0 && (
        <ComposerPrimitive.TriggerPopover
          char="@"
          adapter={mention.adapter}
          className="aui-trigger-popover"
          data-testid="agent-mention-popover"
        >
          <ComposerPrimitive.TriggerPopover.Directive {...mention.directive} />
          <TriggerPopoverHeader title={t('agents.mentionGroupTools')} />
          <ComposerPrimitive.TriggerPopoverItems className="aui-trigger-popover-list">
            {(items) =>
              items.length === 0 ? (
                <div className="aui-trigger-popover-empty">
                  {t('agents.composerTriggerEmpty')}
                </div>
              ) : (
                items.slice(0, 14).map((item, index) => (
                  <ComposerPrimitive.TriggerPopoverItem
                    key={`${item.type}-${item.id}`}
                    item={item}
                    index={index}
                    className="aui-trigger-popover-item"
                  >
                    <span className="aui-trigger-popover-icon">
                      {renderCommandIcon(
                        typeof item.metadata?.icon === 'string' ? item.metadata.icon : undefined,
                      )}
                    </span>
                    <span className="aui-trigger-popover-body">
                      <span className="aui-trigger-popover-label">{item.label}</span>
                      {item.description && (
                        <span className="aui-trigger-popover-desc">{item.description}</span>
                      )}
                    </span>
                  </ComposerPrimitive.TriggerPopoverItem>
                ))
              )
            }
          </ComposerPrimitive.TriggerPopoverItems>
        </ComposerPrimitive.TriggerPopover>
      )}
    </>
  );
};
