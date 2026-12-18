import React, { createContext, useCallback, useContext, useEffect, useId, useMemo, useRef, useState } from 'react';
import { useLocation } from 'react-router-dom';
import { normalizePath } from '@/shared/utils/navigation';

interface DirtyGuardContextValue {
  dirtyTabKeys: ReadonlySet<string>;
  setDirty: (tabKey: string, guardId: string, dirty: boolean) => void;
  isTabDirty: (tabKey: string) => boolean;
  clearTabDirty: (tabKey: string) => void;
  clearAllDirty: () => void;
}

const EMPTY_SET: ReadonlySet<string> = new Set();

const DirtyGuardContext = createContext<DirtyGuardContextValue>({
  dirtyTabKeys: EMPTY_SET,
  setDirty: () => {},
  isTabDirty: () => false,
  clearTabDirty: () => {},
  clearAllDirty: () => {},
});

export const DirtyGuardProvider: React.FC<{ children: React.ReactNode }> = ({ children }) => {
  const guardsByTabRef = useRef<Map<string, Set<string>>>(new Map());
  const [dirtyTabKeys, setDirtyTabKeys] = useState<ReadonlySet<string>>(() => new Set());

  const syncDirtySet = useCallback(() => {
    const next = new Set<string>();
    for (const [tabKey, guards] of guardsByTabRef.current.entries()) {
      if (guards.size > 0) {
        next.add(tabKey);
      }
    }
    setDirtyTabKeys(next);
  }, []);

  const setDirty = useCallback(
    (tabKey: string, guardId: string, dirty: boolean) => {
      const normalized = normalizePath(tabKey);
      const map = guardsByTabRef.current;
      let guards = map.get(normalized);
      if (dirty) {
        if (!guards) {
          guards = new Set<string>();
          map.set(normalized, guards);
        }
        if (guards.has(guardId)) return;
        guards.add(guardId);
      } else {
        if (!guards || !guards.has(guardId)) return;
        guards.delete(guardId);
        if (guards.size === 0) {
          map.delete(normalized);
        }
      }
      syncDirtySet();
    },
    [syncDirtySet],
  );

  const isTabDirty = useCallback((tabKey: string) => {
    const normalized = normalizePath(tabKey);
    const guards = guardsByTabRef.current.get(normalized);
    return Boolean(guards && guards.size > 0);
  }, []);

  const clearTabDirty = useCallback(
    (tabKey: string) => {
      const normalized = normalizePath(tabKey);
      if (!guardsByTabRef.current.delete(normalized)) return;
      syncDirtySet();
    },
    [syncDirtySet],
  );

  const clearAllDirty = useCallback(() => {
    if (guardsByTabRef.current.size === 0) return;
    guardsByTabRef.current.clear();
    setDirtyTabKeys(new Set());
  }, []);

  const value = useMemo<DirtyGuardContextValue>(
    () => ({
      dirtyTabKeys,
      setDirty,
      isTabDirty,
      clearTabDirty,
      clearAllDirty,
    }),
    [clearAllDirty, clearTabDirty, dirtyTabKeys, isTabDirty, setDirty],
  );

  return React.createElement(DirtyGuardContext.Provider, { value }, children);
};

export function useDirtyGuardRegistry(): DirtyGuardContextValue {
  return useContext(DirtyGuardContext);
}

/**
 * Marks the current route/tab as having unsaved changes so desktop tab close/eviction
 * and browser unload prompt the user before discarding edits.
 */
export function useDirtyGuard(isDirty: boolean, explicitTabKey?: string): void {
  const { setDirty } = useDirtyGuardRegistry();
  const location = useLocation();
  const guardId = useId();
  const tabKey = normalizePath(explicitTabKey ?? location.pathname);

  useEffect(() => {
    setDirty(tabKey, guardId, isDirty);
    return () => {
      setDirty(tabKey, guardId, false);
    };
  }, [guardId, isDirty, setDirty, tabKey]);

  useEffect(() => {
    if (!isDirty) return;
    const onBeforeUnload = (event: BeforeUnloadEvent) => {
      event.preventDefault();
      event.returnValue = '';
    };
    window.addEventListener('beforeunload', onBeforeUnload);
    return () => window.removeEventListener('beforeunload', onBeforeUnload);
  }, [isDirty]);
}
