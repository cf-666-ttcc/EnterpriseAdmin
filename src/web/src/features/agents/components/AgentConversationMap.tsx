import React, { useMemo } from 'react';
import { useAuiState } from '@assistant-ui/react';
import { Tooltip } from 'antd';
import { useI18n } from '@/shared/i18n';

interface TurnMarker {
  messageId: string;
  index: number;
  preview: string;
}

export const AgentConversationMap: React.FC = () => {
  const { t } = useI18n();
  const messages = useAuiState((s) => s.thread.messages);

  const turns = useMemo<TurnMarker[]>(() => {
    const result: TurnMarker[] = [];
    let turnIndex = 0;
    for (const msg of messages) {
      if (msg.role !== 'user') continue;
      turnIndex += 1;
      const text = msg.parts
        .filter((part) => part.type === 'text')
        .map((part) => part.text)
        .join(' ')
        .trim();
      const preview = text.length > 44 ? `${text.slice(0, 44)}…` : text || `#${turnIndex}`;
      result.push({
        messageId: msg.id,
        index: turnIndex,
        preview,
      });
    }
    return result;
  }, [messages]);

  if (turns.length < 3) {
    return null;
  }

  const scrollToMessage = (messageId: string) => {
    const target = document.querySelector(`[data-message-id="${CSS.escape(messageId)}"]`);
    if (target) {
      target.scrollIntoView({ behavior: 'smooth', block: 'center' });
    }
  };

  return (
    <nav
      className="aui-conv-map"
      aria-label={t('agents.conversationMapAria')}
      data-testid="agent-conversation-map"
    >
      {turns.map((turn) => (
        <Tooltip
          key={turn.messageId}
          placement="left"
          title={t('agents.conversationMapTurnTooltip', {
            index: turn.index,
            preview: turn.preview,
          })}
        >
          <button
            type="button"
            className="aui-conv-map-tick"
            aria-label={t('agents.conversationMapTurnTooltip', {
              index: turn.index,
              preview: turn.preview,
            })}
            onClick={() => scrollToMessage(turn.messageId)}
          />
        </Tooltip>
      ))}
    </nav>
  );
};
