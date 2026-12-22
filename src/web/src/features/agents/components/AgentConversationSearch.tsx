import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { useAuiState } from '@assistant-ui/react';
import { CloseOutlined, DownOutlined, SearchOutlined, UpOutlined } from '@ant-design/icons';
import { useI18n } from '@/shared/i18n';

interface SearchHit {
  id: string;
  messageId: string;
  before: string;
  match: string;
  after: string;
  position: number;
}

interface AgentConversationSearchProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
}

const CONTEXT_CHARS = 24;

export const AgentConversationSearch: React.FC<AgentConversationSearchProps> = ({
  open,
  onOpenChange,
}) => {
  const { t } = useI18n();
  const messages = useAuiState((s) => s.thread.messages);
  const [query, setQuery] = useState('');
  const [activeIndex, setActiveIndex] = useState(0);
  const inputRef = useRef<HTMLInputElement | null>(null);

  useEffect(() => {
    const handleKeyDown = (e: KeyboardEvent) => {
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'f') {
        e.preventDefault();
        onOpenChange(true);
        window.setTimeout(() => {
          inputRef.current?.focus();
          inputRef.current?.select();
        }, 0);
      } else if (e.key === 'Escape' && open) {
        onOpenChange(false);
      }
    };

    window.addEventListener('keydown', handleKeyDown);
    return () => window.removeEventListener('keydown', handleKeyDown);
  }, [onOpenChange, open]);

  useEffect(() => {
    if (open) {
      window.setTimeout(() => {
        inputRef.current?.focus();
      }, 0);
    }
  }, [open]);

  const hits = useMemo<SearchHit[]>(() => {
    const trimmed = query.trim();
    if (!trimmed) return [];
    const needle = trimmed.toLowerCase();
    const found: SearchHit[] = [];

    messages.forEach((msg, msgIndex) => {
      const text = msg.parts
        .filter((part) => part.type === 'text')
        .map((part) => part.text)
        .join(' ');
      if (!text) return;

      const haystack = text.toLowerCase();
      let from = 0;
      let at: number;
      while ((at = haystack.indexOf(needle, from)) !== -1) {
        found.push({
          id: `${msg.id}-${at}`,
          messageId: msg.id,
          before: text.slice(Math.max(0, at - CONTEXT_CHARS), at),
          match: text.slice(at, at + trimmed.length),
          after: text.slice(at + trimmed.length, at + trimmed.length + CONTEXT_CHARS),
          position: (msgIndex / Math.max(1, messages.length - 1)) * 100,
        });
        from = at + trimmed.length;
        if (found.length >= 200) return;
      }
    });

    return found;
  }, [messages, query]);

  const clampedIndex = hits.length === 0 ? -1 : Math.min(activeIndex, hits.length - 1);
  const activeHit = clampedIndex >= 0 ? hits[clampedIndex] : null;

  const scrollToHit = useCallback((hit: SearchHit | undefined) => {
    if (!hit) return;
    const el = document.querySelector(`[data-message-id="${CSS.escape(hit.messageId)}"]`);
    if (el) {
      el.scrollIntoView({ behavior: 'smooth', block: 'center' });
    }
  }, []);

  const step = useCallback(
    (delta: number) => {
      if (hits.length === 0) return;
      const base = clampedIndex < 0 ? 0 : clampedIndex;
      const next = (base + delta + hits.length) % hits.length;
      setActiveIndex(next);
      scrollToHit(hits[next]);
    },
    [clampedIndex, hits, scrollToHit],
  );

  if (!open) return null;

  return (
    <div
      className="aui-conv-search"
      data-slot="conversation-search"
      data-testid="agent-conversation-search"
    >
      <div className="aui-conv-search-bar">
        <SearchOutlined className="aui-conv-search-icon" />
        <input
          ref={inputRef}
          type="text"
          className="aui-conv-search-input"
          aria-label={t('agents.searchPlaceholder')}
          placeholder={t('agents.searchPlaceholder')}
          value={query}
          data-testid="agent-conversation-search-input"
          onChange={(e) => {
            setQuery(e.target.value);
            setActiveIndex(0);
          }}
          onKeyDown={(e) => {
            if (e.key === 'Enter') {
              e.preventDefault();
              step(e.shiftKey ? -1 : 1);
            }
          }}
        />
        <span className="aui-conv-search-count" data-testid="agent-conversation-search-count">
          {hits.length > 0 ? `${clampedIndex + 1} / ${hits.length}` : t('agents.searchNoMatches')}
        </span>
        <button
          type="button"
          className="aui-icon-btn"
          style={{ width: 24, height: 24 }}
          disabled={hits.length === 0}
          aria-label={t('agents.searchPrevAria')}
          onClick={() => step(-1)}
        >
          <UpOutlined style={{ fontSize: 11 }} />
        </button>
        <button
          type="button"
          className="aui-icon-btn"
          style={{ width: 24, height: 24 }}
          disabled={hits.length === 0}
          aria-label={t('agents.searchNextAria')}
          onClick={() => step(1)}
        >
          <DownOutlined style={{ fontSize: 11 }} />
        </button>
        <button
          type="button"
          className="aui-icon-btn"
          style={{ width: 24, height: 24 }}
          aria-label={t('agents.searchCloseAria')}
          onClick={() => onOpenChange(false)}
        >
          <CloseOutlined style={{ fontSize: 11 }} />
        </button>
      </div>

      {activeHit && (
        <div className="aui-conv-search-preview">
          <span>{activeHit.before}</span>
          <mark className="aui-conv-search-mark">{activeHit.match}</mark>
          <span>{activeHit.after}</span>
        </div>
      )}

      {hits.length > 0 && (
        <div className="aui-conv-search-track" aria-hidden="true">
          {hits.map((hit, idx) => (
            <span
              key={hit.id}
              className={`aui-conv-search-tick${idx === clampedIndex ? ' is-active' : ''}`}
              style={{ insetInlineStart: `${hit.position}%` }}
            />
          ))}
        </div>
      )}
    </div>
  );
};
