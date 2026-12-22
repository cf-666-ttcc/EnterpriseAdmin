import { useCallback, useEffect, useRef, useState } from 'react';
import { useAui, useAuiState } from '@assistant-ui/react';

const DRAFT_STORAGE_KEY = 'ea:agent-composer-drafts:v1';
const MAX_SAVED_DRAFTS = 20;
const DRAFT_TTL_MS = 7 * 24 * 60 * 60 * 1000;
const SAVE_DEBOUNCE_MS = 350;

interface DraftEntry {
  text: string;
  updatedAt: number;
}

type DraftMap = Record<string, DraftEntry>;

function readDraftMap(): DraftMap {
  if (typeof window === 'undefined' || !window.localStorage) return {};
  try {
    const raw = window.localStorage.getItem(DRAFT_STORAGE_KEY);
    if (!raw) return {};
    const parsed = JSON.parse(raw) as unknown;
    if (!parsed || typeof parsed !== 'object') return {};
    const now = Date.now();
    const cleaned: DraftMap = {};
    for (const [key, entry] of Object.entries(parsed as Record<string, unknown>)) {
      if (
        entry
        && typeof entry === 'object'
        && typeof (entry as DraftEntry).text === 'string'
        && typeof (entry as DraftEntry).updatedAt === 'number'
        && (entry as DraftEntry).text.trim().length > 0
        && now - (entry as DraftEntry).updatedAt <= DRAFT_TTL_MS
      ) {
        cleaned[key] = {
          text: (entry as DraftEntry).text,
          updatedAt: (entry as DraftEntry).updatedAt,
        };
      }
    }
    return cleaned;
  } catch {
    return {};
  }
}

function writeDraftMap(map: DraftMap): void {
  if (typeof window === 'undefined' || !window.localStorage) return;
  try {
    const entries = Object.entries(map)
      .sort((a, b) => b[1].updatedAt - a[1].updatedAt)
      .slice(0, MAX_SAVED_DRAFTS);
    const trimmed = Object.fromEntries(entries);
    if (entries.length === 0) {
      window.localStorage.removeItem(DRAFT_STORAGE_KEY);
    } else {
      window.localStorage.setItem(DRAFT_STORAGE_KEY, JSON.stringify(trimmed));
    }
  } catch {
    // Ignore browser storage quota or privacy-mode restrictions
  }
}

export function clearStoredComposerDraft(sessionId: string | null | undefined): void {
  const key = sessionId || '__draft__';
  const map = readDraftMap();
  if (key in map) {
    delete map[key];
    writeDraftMap(map);
  }
}

interface DraftSlotState {
  key: string;
  draft: string | null;
  dismissed: boolean;
}

function loadDraftSlot(storageKey: string): DraftSlotState {
  const saved = readDraftMap()[storageKey]?.text;
  return {
    key: storageKey,
    draft: saved && saved.trim().length > 0 ? saved : null,
    dismissed: false,
  };
}

export function useComposerDraft(sessionId: string | null | undefined, disabled: boolean) {
  const aui = useAui();
  const composerText = useAuiState((s) => s.composer.text);
  const storageKey = sessionId || '__draft__';
  const [slot, setSlot] = useState<DraftSlotState>(() => loadDraftSlot(storageKey));
  const userEditedKeyRef = useRef<string | null>(null);

  if (slot.key !== storageKey) {
    setSlot(loadDraftSlot(storageKey));
  }

  // Debounced auto-save when user types in composer
  useEffect(() => {
    if (disabled) return undefined;

    if (composerText.trim().length > 0) {
      userEditedKeyRef.current = storageKey;
      const timer = window.setTimeout(() => {
        const map = readDraftMap();
        map[storageKey] = { text: composerText, updatedAt: Date.now() };
        writeDraftMap(map);
      }, SAVE_DEBOUNCE_MS);
      return () => window.clearTimeout(timer);
    }

    if (userEditedKeyRef.current === storageKey) {
      const timer = window.setTimeout(() => {
        clearStoredComposerDraft(storageKey);
      }, SAVE_DEBOUNCE_MS);
      return () => window.clearTimeout(timer);
    }

    return undefined;
  }, [composerText, disabled, storageKey]);

  const restoreDraft = useCallback(() => {
    if (!slot.draft) return;
    aui.composer().setText(slot.draft);
    userEditedKeyRef.current = storageKey;
    setSlot({ key: storageKey, draft: null, dismissed: true });
  }, [aui, slot.draft, storageKey]);

  const dismissDraft = useCallback(() => {
    clearStoredComposerDraft(storageKey);
    userEditedKeyRef.current = null;
    setSlot({ key: storageKey, draft: null, dismissed: true });
  }, [storageKey]);

  const visibleDraft =
    !disabled
    && !slot.dismissed
    && composerText.trim().length === 0
    ? slot.draft
    : null;

  return {
    restorableDraft: visibleDraft,
    restoreDraft,
    dismissDraft,
  };
}
