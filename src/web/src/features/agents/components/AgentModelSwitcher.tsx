import React, { useCallback, useEffect, useId, useMemo, useRef, useState } from 'react';
import { BulbOutlined } from '@ant-design/icons';
import { useAui } from '@assistant-ui/react';
import { useI18n } from '@/shared/i18n';
import type { AgentProviderOptionDto, AgentReasoningEffort } from '../types';

export interface AgentModelSwitcherProps {
  providers: AgentProviderOptionDto[];
  selectedProviderId: string | null;
  selectedModel: string | null;
  fallbackProviderName?: string | null;
  isProviderAvailable: boolean;
  disabled: boolean;
  switching: boolean;
  blockedByApproval: boolean;
  endpointHost?: string | null;
  reasoningEffort?: AgentReasoningEffort;
  onReasoningEffortChange?: (effort: AgentReasoningEffort) => void;
  side?: 'top' | 'bottom';
  align?: 'start' | 'end';
  onSelect: (providerId: string, model: string) => void;
}

const EFFORT_OPTIONS: ReadonlyArray<{
  value: AgentReasoningEffort;
  labelKey: string;
}> = [
  { value: 'auto', labelKey: 'agents.reasoningEffort.auto' },
  { value: 'none', labelKey: 'agents.reasoningEffort.none' },
  { value: 'low', labelKey: 'agents.reasoningEffort.low' },
  { value: 'medium', labelKey: 'agents.reasoningEffort.medium' },
  { value: 'high', labelKey: 'agents.reasoningEffort.high' },
  { value: 'xhigh', labelKey: 'agents.reasoningEffort.xhigh' },
];

interface FlattenedModelEntry {
  key: string;
  flatIndex: number;
  providerId: string;
  providerName: string;
  providerType: string;
  endpointHost: string | null;
  contextWindowTokens: number | null;
  model: string;
  isDefault: boolean;
  searchText: string;
}

interface ProviderGroupEntry {
  provider: AgentProviderOptionDto;
  items: FlattenedModelEntry[];
}

function formatContextCompact(tokens: number): string {
  if (tokens >= 1_000_000) {
    const m = tokens / 1_000_000;
    return `${Number.isInteger(m) ? m : m.toFixed(1)}M`;
  }
  if (tokens >= 1_000) {
    return `${Math.round(tokens / 1_000)}K`;
  }
  return String(tokens);
}

const ProviderMark: React.FC<{ providerName: string; model?: string | null }> = ({
  providerName,
  model,
}) => {
  const hint = `${providerName} ${model ?? ''}`.toLowerCase();
  let monogram = 'AI';
  let tone = 'neutral';

  if (hint.includes('openai') || hint.includes('gpt') || /\bo[134]\b/.test(hint)) {
    monogram = 'O';
    tone = 'openai';
  } else if (hint.includes('claude') || hint.includes('anthropic')) {
    monogram = 'C';
    tone = 'anthropic';
  } else if (hint.includes('gemini') || hint.includes('google')) {
    monogram = 'G';
    tone = 'gemini';
  } else if (hint.includes('deepseek')) {
    monogram = 'DS';
    tone = 'deepseek';
  } else if (hint.includes('qwen') || hint.includes('dashscope')) {
    monogram = 'Q';
    tone = 'qwen';
  } else if (hint.includes('grok') || hint.includes('xai')) {
    monogram = 'X';
    tone = 'neutral';
  } else if (hint.includes('glm') || hint.includes('zhipu')) {
    monogram = 'Z';
    tone = 'qwen';
  } else if (providerName.trim().length > 0) {
    monogram = providerName.trim().slice(0, 1).toUpperCase();
  }

  return (
    <span className={`aui-ms-mark is-${tone}`} aria-hidden="true">
      {monogram}
    </span>
  );
};

const SearchIcon: React.FC = () => (
  <svg
    className="aui-ms-search-icon"
    viewBox="0 0 16 16"
    fill="none"
    stroke="currentColor"
    strokeWidth="1.6"
    strokeLinecap="round"
    strokeLinejoin="round"
    aria-hidden="true"
  >
    <circle cx="7.25" cy="7.25" r="4.75" />
    <path d="m13.5 13.5-2.8-2.8" />
  </svg>
);

const ChevronIcon: React.FC<{ open: boolean }> = ({ open }) => (
  <svg
    className={`aui-ms-chevron${open ? ' is-open' : ''}`}
    viewBox="0 0 16 16"
    fill="none"
    stroke="currentColor"
    strokeWidth="1.6"
    strokeLinecap="round"
    strokeLinejoin="round"
    aria-hidden="true"
  >
    <path d="m4.5 6.5 3.5 3.5 3.5-3.5" />
  </svg>
);

const CheckIcon: React.FC = () => (
  <svg
    className="aui-ms-check-icon"
    viewBox="0 0 16 16"
    fill="none"
    stroke="currentColor"
    strokeWidth="2"
    strokeLinecap="round"
    strokeLinejoin="round"
    aria-hidden="true"
  >
    <path d="m3.5 8.5 3 3 6-6.5" />
  </svg>
);

const SpinnerIcon: React.FC = () => (
  <svg
    className="aui-ms-spinner"
    viewBox="0 0 16 16"
    fill="none"
    stroke="currentColor"
    strokeWidth="1.8"
    strokeLinecap="round"
    aria-hidden="true"
  >
    <path d="M8 2.5a5.5 5.5 0 1 1-3.9 1.6" />
  </svg>
);

export const AgentModelSwitcher: React.FC<AgentModelSwitcherProps> = ({
  providers,
  selectedProviderId,
  selectedModel,
  fallbackProviderName,
  isProviderAvailable,
  disabled,
  switching,
  blockedByApproval,
  endpointHost,
  reasoningEffort = 'auto',
  onReasoningEffortChange,
  side = 'top',
  align = 'start',
  onSelect,
}) => {
  const { t } = useI18n();
  const aui = useAui();
  const rootRef = useRef<HTMLDivElement | null>(null);
  const triggerRef = useRef<HTMLButtonElement | null>(null);
  const searchInputRef = useRef<HTMLInputElement | null>(null);
  const listboxRef = useRef<HTMLDivElement | null>(null);
  const listboxId = useId();
  const optionIdPrefix = useId();

  const [open, setOpen] = useState(false);
  const [query, setQuery] = useState('');
  const [activeIndex, setActiveIndex] = useState(0);

  const canSwitch = providers.length > 0 && !disabled && !blockedByApproval;
  const isOpen = canSwitch && open;

  const matchedProvider = useMemo(
    () => providers.find((p) => p.id === selectedProviderId) ?? null,
    [providers, selectedProviderId],
  );

  const resolvedProviderName = matchedProvider?.name ?? fallbackProviderName ?? '';

  // Register active model and reasoning effort into assistant-ui's runtime ModelContext
  // so header/consumers can read `useAuiState((s) => s.modelContext.modelName)` cleanly.
  useEffect(() => {
    if (!selectedModel) return;
    const registeredLabel = resolvedProviderName
      ? `${resolvedProviderName} · ${selectedModel}`
      : selectedModel;
    return aui.modelContext.register({
      getModelContext: () => ({
        config: {
          modelName: registeredLabel,
          ...(reasoningEffort !== 'auto' ? { reasoningEffort } : {}),
        },
      }),
    });
  }, [aui, reasoningEffort, resolvedProviderName, selectedModel]);

  const groupedModels = useMemo<ProviderGroupEntry[]>(() => {
    const normalized = query.trim().toLowerCase();
    const groups: ProviderGroupEntry[] = [];
    let flatIndex = 0;

    for (const provider of providers) {
      const items: FlattenedModelEntry[] = [];
      for (const model of provider.models) {
        const searchText =
          `${provider.name} ${provider.providerType} ${provider.endpointHost ?? ''} ${model}`.toLowerCase();
        if (normalized && !searchText.includes(normalized)) {
          continue;
        }
        items.push({
          key: `${provider.id}::${model}`,
          flatIndex,
          providerId: provider.id,
          providerName: provider.name,
          providerType: provider.providerType,
          endpointHost: provider.endpointHost,
          contextWindowTokens: provider.contextWindowTokens,
          model,
          isDefault: provider.defaultModel === model,
          searchText,
        });
        flatIndex += 1;
      }
      if (items.length > 0) {
        groups.push({ provider, items });
      }
    }

    return groups;
  }, [providers, query]);

  const flatEntries = useMemo(
    () => groupedModels.flatMap((group) => group.items),
    [groupedModels],
  );

  const clampedActiveIndex =
    flatEntries.length === 0 ? -1 : Math.min(activeIndex, flatEntries.length - 1);

  const closeMenu = useCallback((restoreFocus: boolean) => {
    setOpen(false);
    setQuery('');
    if (restoreFocus) {
      triggerRef.current?.focus();
    }
  }, []);

  const openMenu = useCallback(() => {
    if (!canSwitch) return;
    setQuery('');
    const currentIdx = providers
      .flatMap((p) => p.models.map((m) => ({ providerId: p.id, model: m })))
      .findIndex((item) => item.providerId === selectedProviderId && item.model === selectedModel);
    setActiveIndex(currentIdx >= 0 ? currentIdx : 0);
    setOpen(true);
  }, [canSwitch, providers, selectedModel, selectedProviderId]);

  const selectEntry = useCallback(
    (entry: FlattenedModelEntry) => {
      const unchanged =
        entry.providerId === selectedProviderId && entry.model === selectedModel;
      setOpen(false);
      setQuery('');
      triggerRef.current?.focus();
      if (!unchanged) {
        onSelect(entry.providerId, entry.model);
      }
    },
    [onSelect, selectedModel, selectedProviderId],
  );

  useEffect(() => {
    if (!isOpen) return;
    const rafId =
      typeof requestAnimationFrame === 'function'
        ? requestAnimationFrame(() => searchInputRef.current?.focus())
        : 0;
    if (!rafId) {
      searchInputRef.current?.focus();
    }

    const handlePointerDown = (event: PointerEvent) => {
      if (rootRef.current && !rootRef.current.contains(event.target as Node)) {
        closeMenu(false);
      }
    };

    const handleDocumentKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape') {
        event.preventDefault();
        closeMenu(true);
      }
    };

    document.addEventListener('pointerdown', handlePointerDown);
    document.addEventListener('keydown', handleDocumentKeyDown);
    return () => {
      if (rafId && typeof cancelAnimationFrame === 'function') {
        cancelAnimationFrame(rafId);
      }
      document.removeEventListener('pointerdown', handlePointerDown);
      document.removeEventListener('keydown', handleDocumentKeyDown);
    };
  }, [closeMenu, isOpen]);

  useEffect(() => {
    if (!isOpen || clampedActiveIndex < 0) return;
    const target = listboxRef.current?.querySelector<HTMLElement>('[data-active="true"]');
    if (target && typeof target.scrollIntoView === 'function') {
      target.scrollIntoView({ block: 'nearest' });
    }
  }, [clampedActiveIndex, isOpen]);

  const handleTriggerKeyDown = (event: React.KeyboardEvent<HTMLButtonElement>) => {
    if (!canSwitch) return;
    if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
      event.preventDefault();
      openMenu();
    }
  };

  const handleSearchKeyDown = (event: React.KeyboardEvent<HTMLInputElement>) => {
    if (event.key === 'ArrowDown') {
      event.preventDefault();
      if (flatEntries.length > 0) {
        setActiveIndex((prev) => (prev + 1) % flatEntries.length);
      }
      return;
    }
    if (event.key === 'ArrowUp') {
      event.preventDefault();
      if (flatEntries.length > 0) {
        setActiveIndex((prev) => (prev - 1 + flatEntries.length) % flatEntries.length);
      }
      return;
    }
    if (event.key === 'Home') {
      event.preventDefault();
      if (flatEntries.length > 0) setActiveIndex(0);
      return;
    }
    if (event.key === 'End') {
      event.preventDefault();
      if (flatEntries.length > 0) setActiveIndex(flatEntries.length - 1);
      return;
    }
    if (event.key === 'Enter') {
      event.preventDefault();
      event.stopPropagation();
      if (clampedActiveIndex >= 0 && flatEntries[clampedActiveIndex]) {
        selectEntry(flatEntries[clampedActiveIndex]);
      }
      return;
    }
    if (event.key === 'Escape') {
      event.preventDefault();
      event.stopPropagation();
      closeMenu(true);
    }
  };

  const activeHost = matchedProvider?.endpointHost ?? endpointHost ?? null;
  const activeOptionId =
    isOpen && clampedActiveIndex >= 0
      ? `${optionIdPrefix}-opt-${clampedActiveIndex}`
      : undefined;

  const fullModelLabel = resolvedProviderName && selectedModel
    ? t('agents.sessionPinnedCompact', {
        provider: resolvedProviderName,
        model: selectedModel,
      })
    : (selectedModel || '-');

  const triggerTooltip = blockedByApproval
    ? t('agents.modelSwitcherBlockedApprovalHint')
    : `${fullModelLabel} · ${t('agents.modelSwitcherTooltip')}`;

  if (providers.length === 0) {
    return (
      <div className="aui-ms-root" data-slot="model-selector">
        <span
          className={`aui-ms-trigger is-static${isProviderAvailable ? '' : ' is-warning'}`}
          data-slot="model-selector-trigger"
          data-testid="agent-composer-model-switcher"
          title={fullModelLabel}
        >
          <ProviderMark providerName={resolvedProviderName} model={selectedModel} />
          <span className="aui-ms-trigger-label">
            <span className="aui-ms-trigger-model">{selectedModel || '-'}</span>
          </span>
        </span>
      </div>
    );
  }

  return (
    <div ref={rootRef} className="aui-ms-root" data-slot="model-selector">
      <button
        ref={triggerRef}
        type="button"
        role="combobox"
        aria-haspopup="listbox"
        aria-expanded={isOpen}
        aria-controls={listboxId}
        aria-label={triggerTooltip}
        title={triggerTooltip}
        disabled={!canSwitch}
        className={`aui-ms-trigger${isProviderAvailable ? '' : ' is-warning'}${isOpen ? ' is-open' : ''}`}
        data-slot="model-selector-trigger"
        data-testid="agent-composer-model-switcher"
        onClick={() => {
          if (isOpen) {
            closeMenu(false);
          } else {
            openMenu();
          }
        }}
        onKeyDown={handleTriggerKeyDown}
      >
        {switching ? (
          <SpinnerIcon />
        ) : (
          <ProviderMark providerName={resolvedProviderName} model={selectedModel} />
        )}
        <span className="aui-ms-trigger-label">
          <span className="aui-ms-trigger-model">{selectedModel ?? '-'}</span>
        </span>
        {reasoningEffort !== 'auto' && (
          <span
            className="aui-ms-trigger-effort"
            data-testid="agent-model-effort-badge"
            title={`${t('agents.reasoningEffortLabel')}: ${t(`agents.reasoningEffort.${reasoningEffort}`)}`}
          >
            <BulbOutlined className="aui-ms-effort-icon" />
            <span>
              {t('agents.reasoningEffortBadge', {
                level: t(`agents.reasoningEffort.${reasoningEffort}`),
              })}
            </span>
          </span>
        )}
        <ChevronIcon open={isOpen} />
      </button>

      {isOpen && (
        <div
          className={`aui-ms-content is-side-${side} is-align-${align}`}
          data-slot="model-selector-content"
          data-side={side}
          data-testid="agent-model-switcher-menu"
        >
          <div className="aui-ms-search-row">
            <SearchIcon />
            <input
              ref={searchInputRef}
              type="text"
              className="aui-ms-search-input"
              data-slot="model-selector-search"
              data-testid="agent-model-switcher-search"
              value={query}
              placeholder={t('agents.modelSwitcherSearchPlaceholder')}
              aria-label={t('agents.modelSwitcherSearchPlaceholder')}
              aria-controls={listboxId}
              aria-activedescendant={activeOptionId}
              autoComplete="off"
              spellCheck={false}
              onChange={(e) => {
                setQuery(e.target.value);
                setActiveIndex(0);
              }}
              onKeyDown={handleSearchKeyDown}
            />
            {query && (
              <button
                type="button"
                className="aui-ms-search-clear"
                aria-label={t('agents.actionCancel')}
                onClick={() => {
                  setQuery('');
                  setActiveIndex(0);
                  searchInputRef.current?.focus();
                }}
              >
                ×
              </button>
            )}
          </div>

          <div
            ref={listboxRef}
            id={listboxId}
            role="listbox"
            aria-label={t('agents.modelSwitcherTitle')}
            className="aui-ms-list"
            data-slot="model-selector-list"
          >
            {groupedModels.length === 0 ? (
              <div className="aui-ms-empty" data-slot="model-selector-empty">
                {t('agents.modelSwitcherEmptySearch')}
              </div>
            ) : (
              groupedModels.map((group) => (
                <div
                  key={group.provider.id}
                  role="group"
                  aria-label={group.provider.name}
                  className="aui-ms-group"
                  data-slot="model-selector-group"
                >
                  <div className="aui-ms-group-heading">
                    <span className="aui-ms-group-name">{group.provider.name}</span>
                    {group.provider.contextWindowTokens != null && (
                      <span className="aui-ms-group-ctx">
                        {formatContextCompact(group.provider.contextWindowTokens)}
                      </span>
                    )}
                  </div>

                  {group.items.map((entry) => {
                    const itemIndex = entry.flatIndex;
                    const isSelected =
                      entry.providerId === selectedProviderId && entry.model === selectedModel;
                    const isHighlighted = itemIndex === clampedActiveIndex;

                    return (
                      <button
                        key={entry.key}
                        id={`${optionIdPrefix}-opt-${itemIndex}`}
                        type="button"
                        role="option"
                        aria-selected={isSelected}
                        disabled={switching}
                        className={`aui-ms-item${isSelected ? ' is-selected' : ''}${isHighlighted ? ' is-active' : ''}`}
                        data-slot="model-selector-item"
                        data-active={isHighlighted ? 'true' : undefined}
                        data-testid={`agent-model-option-${entry.providerId}-${entry.model}`}
                        onMouseEnter={() => setActiveIndex(itemIndex)}
                        onMouseDown={(e) => e.preventDefault()}
                        onClick={() => {
                          const unchanged =
                            entry.providerId === selectedProviderId &&
                            entry.model === selectedModel;
                          setOpen(false);
                          setQuery('');
                          triggerRef.current?.focus();
                          if (!unchanged) {
                            onSelect(entry.providerId, entry.model);
                          }
                        }}
                      >
                        <ProviderMark providerName={entry.providerName} model={entry.model} />
                        <span className="aui-ms-item-main">
                          <span className="aui-ms-item-name">{entry.model}</span>
                          {entry.isDefault && (
                            <span className="aui-ms-item-badge">
                              {t('agents.providersDefaultTag')}
                            </span>
                          )}
                        </span>
                        <span className="aui-ms-item-check" aria-hidden="true">
                          {isSelected && <CheckIcon />}
                        </span>
                      </button>
                    );
                  })}
                </div>
              ))
            )}
          </div>

          {onReasoningEffortChange && (
            <div className="aui-ms-effort-row" data-slot="model-selector-effort">
              <div className="aui-ms-effort-header">
                <span className="aui-ms-effort-label">{t('agents.reasoningEffortLabel')}</span>
                <span className="aui-ms-effort-hint">
                  {reasoningEffort === 'auto' || reasoningEffort === 'none'
                    ? t('agents.reasoningEffortTempActiveHint')
                    : t('agents.reasoningEffortTempOmittedHint')}
                </span>
              </div>
              <div
                role="radiogroup"
                aria-label={t('agents.reasoningEffortLabel')}
                className="aui-ms-effort-group"
              >
                {EFFORT_OPTIONS.map((opt) => {
                  const checked = reasoningEffort === opt.value;
                  return (
                    <button
                      key={opt.value}
                      type="button"
                      role="radio"
                      aria-checked={checked}
                      className={`aui-ms-effort-btn${checked ? ' is-selected' : ''}`}
                      data-testid={`agent-effort-option-${opt.value}`}
                      onMouseDown={(e) => e.preventDefault()}
                      onClick={() => onReasoningEffortChange(opt.value)}
                    >
                      {t(opt.labelKey)}
                    </button>
                  );
                })}
              </div>
            </div>
          )}

          <div className="aui-ms-footer">
            <span className="aui-ms-footer-hint">{t('agents.modelSwitcherKeyboardHint')}</span>
            {activeHost && (
              <span className="aui-ms-footer-host" title={activeHost}>
                {activeHost}
              </span>
            )}
          </div>
        </div>
      )}
    </div>
  );
};
