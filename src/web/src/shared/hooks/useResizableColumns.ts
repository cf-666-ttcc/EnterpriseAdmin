import type React from 'react';
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { useUserPreferences } from '@/app/providers/UserPreferencesContext';
import { ResizableHeaderCell } from '@/shared/components/ResizableTable';

export const MIN_COLUMN_WIDTH = 60;
export const MAX_COLUMN_WIDTH = 1200;

export function clampColumnWidth(width: number): number {
  if (!Number.isFinite(width)) return MIN_COLUMN_WIDTH;
  return Math.min(MAX_COLUMN_WIDTH, Math.max(MIN_COLUMN_WIDTH, Math.round(width)));
}

export function getTableColumnKey(
  col: { key?: React.Key; dataIndex?: unknown },
  index: number,
): string {
  if (col.key !== undefined && col.key !== null) return String(col.key);
  if (col.dataIndex !== undefined && col.dataIndex !== null) {
    return Array.isArray(col.dataIndex) ? col.dataIndex.join('.') : String(col.dataIndex);
  }
  return `col_${index}`;
}

export interface ResizableColumnLike {
  key?: React.Key;
  dataIndex?: unknown;
  title?: unknown;
  width?: number | string;
  children?: unknown;
  onHeaderCell?: (column: never, index?: number) => React.ThHTMLAttributes<HTMLElement>;
}

export interface UseResizableColumnsOptions {
  /** Persist column widths under UserPreferencesContext (`tables.<tableKey>.columnWidths`). */
  tableKey?: string;
  /** Column keys where manual resizing should be disabled. */
  disabledKeys?: ReadonlySet<string>;
}

export function useResizableColumns<C extends ResizableColumnLike>(
  columns: readonly C[],
  options?: UseResizableColumnsOptions,
) {
  const tableKey = options?.tableKey;
  const disabledKeys = options?.disabledKeys;
  const { getTablePreference, saveTablePreference } = useUserPreferences();
  const tablePref = tableKey ? getTablePreference(tableKey) : undefined;
  const [localWidths, setLocalWidths] = useState<Record<string, number>>({});
  const [liveWidths, setLiveWidths] = useState<Record<string, number>>({});
  const liveWidthsRef = useRef<Record<string, number>>({});
  const liveFrameRef = useRef<number | null>(null);

  const flushLiveWidths = useCallback(() => {
    liveFrameRef.current = null;
    setLiveWidths({ ...liveWidthsRef.current });
  }, []);

  useEffect(
    () => () => {
      if (liveFrameRef.current !== null) {
        window.cancelAnimationFrame(liveFrameRef.current);
      }
    },
    [],
  );

  const committedWidths = useMemo(
    () => (tableKey ? (tablePref?.columnWidths ?? {}) : localWidths),
    [localWidths, tableKey, tablePref?.columnWidths],
  );

  const columnWidths = useMemo(
    () => ({ ...committedWidths, ...liveWidths }),
    [committedWidths, liveWidths],
  );

  const persistWidths = useCallback(
    (nextWidths: Record<string, number>) => {
      const cleaned = Object.keys(nextWidths).length > 0 ? nextWidths : undefined;
      if (tableKey) {
        const currentPref = getTablePreference(tableKey);
        saveTablePreference(tableKey, {
          ...currentPref,
          columnWidths: cleaned,
        });
      } else {
        setLocalWidths(nextWidths);
      }
    },
    [getTablePreference, saveTablePreference, tableKey],
  );

  const handleResizeLive = useCallback(
    (key: string, width: number) => {
      if (liveWidthsRef.current[key] === width) return;
      liveWidthsRef.current = { ...liveWidthsRef.current, [key]: width };
      if (liveFrameRef.current === null) {
        liveFrameRef.current = window.requestAnimationFrame(flushLiveWidths);
      }
    },
    [flushLiveWidths],
  );

  const handleResizeCommit = useCallback(
    (key: string, width: number) => {
      const clamped = clampColumnWidth(width);
      const nextLive = { ...liveWidthsRef.current };
      delete nextLive[key];
      liveWidthsRef.current = nextLive;
      setLiveWidths((prev) => {
        if (!(key in prev)) return prev;
        const next = { ...prev };
        delete next[key];
        return next;
      });
      persistWidths({ ...committedWidths, [key]: clamped });
    },
    [committedWidths, persistWidths],
  );

  const handleResetWidth = useCallback(
    (key: string) => {
      setLiveWidths((prev) => {
        if (!(key in prev)) return prev;
        const next = { ...prev };
        delete next[key];
        return next;
      });
      const nextLive = { ...liveWidthsRef.current };
      delete nextLive[key];
      liveWidthsRef.current = nextLive;
      if (!(key in committedWidths)) return;
      const next = { ...committedWidths };
      delete next[key];
      persistWidths(next);
    },
    [committedWidths, persistWidths],
  );

  const resetAllWidths = useCallback(() => {
    setLiveWidths({});
    if (Object.keys(committedWidths).length === 0) return;
    persistWidths({});
  }, [committedWidths, persistWidths]);

  const resizableColumns = useMemo<C[]>(
    () =>
      columns.map((col, idx) => {
        const hasChildren = Array.isArray(col.children) && col.children.length > 0;
        if (hasChildren) return col;
        const key = getTableColumnKey(col, idx);
        if (disabledKeys?.has(key)) return col;

        const effectiveWidth =
          columnWidths[key] ?? (typeof col.width === 'number' ? col.width : undefined);
        const label = typeof col.title === 'string' ? col.title : key;
        const prevOnHeaderCell = col.onHeaderCell;

        return {
          ...col,
          width: effectiveWidth ?? col.width,
          onHeaderCell: (columnArg: never, indexArg?: number) => {
            const baseProps = prevOnHeaderCell ? prevOnHeaderCell(columnArg, indexArg) : {};
            return {
              ...baseProps,
              resizeColumnKey: key,
              resizeColumnLabel: label,
              currentWidth: effectiveWidth,
              onResizeLive: handleResizeLive,
              onResizeCommit: handleResizeCommit,
              onResetWidth: handleResetWidth,
            } as React.ThHTMLAttributes<HTMLElement>;
          },
        };
      }),
    [columnWidths, columns, disabledKeys, handleResetWidth, handleResizeCommit, handleResizeLive],
  );

  const tableComponents = useMemo(
    () => ({
      header: {
        cell: ResizableHeaderCell,
      },
    }),
    [],
  );

  return {
    columns: resizableColumns,
    components: tableComponents,
    columnWidths,
    committedWidths,
    setColumnWidth: handleResizeCommit,
    resetColumnWidth: handleResetWidth,
    resetAllWidths,
  };
}
