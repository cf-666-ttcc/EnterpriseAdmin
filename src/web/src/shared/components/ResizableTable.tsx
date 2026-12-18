import React, { useEffect, useRef, useState } from 'react';
import { useI18n } from '@/shared/i18n';

const MIN_COLUMN_WIDTH = 60;
const MAX_COLUMN_WIDTH = 1200;
const KEYBOARD_STEP = 16;
const KEYBOARD_FAST_STEP = 48;

function clampWidth(width: number): number {
  if (!Number.isFinite(width)) return MIN_COLUMN_WIDTH;
  return Math.min(MAX_COLUMN_WIDTH, Math.max(MIN_COLUMN_WIDTH, Math.round(width)));
}

export interface ResizableHeaderCellProps extends React.ThHTMLAttributes<HTMLTableCellElement> {
  resizeColumnKey?: string;
  resizeColumnLabel?: string;
  currentWidth?: number;
  onResizeLive?: (key: string, width: number) => void;
  onResizeCommit?: (key: string, width: number) => void;
  onResetWidth?: (key: string) => void;
}

export const ResizableHeaderCell: React.FC<ResizableHeaderCellProps> = ({
  resizeColumnKey,
  resizeColumnLabel,
  currentWidth,
  onResizeLive,
  onResizeCommit,
  onResetWidth,
  className,
  style,
  children,
  onClickCapture,
  ...restProps
}) => {
  const { t } = useI18n();
  const thRef = useRef<HTMLTableCellElement | null>(null);
  const [dragging, setDragging] = useState(false);
  const suppressClickRef = useRef(false);
  const dragCleanupRef = useRef<(() => void) | null>(null);
  const resetTimerRef = useRef<number | null>(null);

  useEffect(() => {
    return () => {
      dragCleanupRef.current?.();
      if (resetTimerRef.current !== null) {
        window.clearTimeout(resetTimerRef.current);
      }
    };
  }, []);

  if (!resizeColumnKey || !onResizeCommit) {
    return (
      <th className={className} style={style} onClickCapture={onClickCapture} {...restProps}>
        {children}
      </th>
    );
  }

  const label = resizeColumnLabel || resizeColumnKey;
  const ariaLabel = t('common.tableColumnResizeHandle', { label });

  const startDrag = (clientX: number) => {
    dragCleanupRef.current?.();
    const measured = thRef.current?.getBoundingClientRect().width ?? 0;
    const startWidth = measured > 0 ? measured : (currentWidth ?? 140);
    let latestWidth = clampWidth(startWidth);
    let moved = false;

    setDragging(true);
    document.body.classList.add('table-col-resizing');

    const handleMove = (nextX: number) => {
      const delta = nextX - clientX;
      if (Math.abs(delta) >= 2) {
        moved = true;
      }
      latestWidth = clampWidth(startWidth + delta);
      onResizeLive?.(resizeColumnKey, latestWidth);
    };

    const onMouseMove = (ev: MouseEvent) => handleMove(ev.clientX);
    const onTouchMove = (ev: TouchEvent) => {
      if (ev.touches[0]) handleMove(ev.touches[0].clientX);
    };

    const cleanup = () => {
      window.removeEventListener('mousemove', onMouseMove);
      window.removeEventListener('mouseup', onFinish);
      window.removeEventListener('touchmove', onTouchMove);
      window.removeEventListener('touchend', onFinish);
      window.removeEventListener('touchcancel', onFinish);
      document.body.classList.remove('table-col-resizing');
      dragCleanupRef.current = null;
    };

    const onFinish = () => {
      cleanup();
      setDragging(false);
      if (moved) {
        suppressClickRef.current = true;
        if (resetTimerRef.current !== null) {
          window.clearTimeout(resetTimerRef.current);
        }
        resetTimerRef.current = window.setTimeout(() => {
          suppressClickRef.current = false;
          resetTimerRef.current = null;
        }, 0);
        onResizeCommit(resizeColumnKey, latestWidth);
      }
    };

    dragCleanupRef.current = cleanup;
    window.addEventListener('mousemove', onMouseMove);
    window.addEventListener('mouseup', onFinish);
    window.addEventListener('touchmove', onTouchMove, { passive: true });
    window.addEventListener('touchend', onFinish);
    window.addEventListener('touchcancel', onFinish);
  };

  const handleKeyDown = (event: React.KeyboardEvent<HTMLSpanElement>) => {
    if (
      event.key !== 'ArrowLeft' &&
      event.key !== 'ArrowRight' &&
      event.key !== 'Home' &&
      event.key !== 'Delete' &&
      event.key !== 'Backspace'
    ) {
      return;
    }
    event.preventDefault();
    event.stopPropagation();
    if (event.key === 'Home' || event.key === 'Delete' || event.key === 'Backspace') {
      onResetWidth?.(resizeColumnKey);
      return;
    }
    const measured = thRef.current?.getBoundingClientRect().width ?? 0;
    const base = measured > 0 ? measured : (currentWidth ?? 140);
    const step = event.shiftKey ? KEYBOARD_FAST_STEP : KEYBOARD_STEP;
    const next = clampWidth(base + (event.key === 'ArrowRight' ? step : -step));
    onResizeCommit(resizeColumnKey, next);
  };

  const mergedClassName = [
    className,
    'table-col-resizable',
    dragging ? 'table-col-resizable-active' : null,
  ]
    .filter(Boolean)
    .join(' ');

  return (
    <th
      ref={thRef}
      className={mergedClassName}
      style={{
        ...style,
        // Preserve sticky positioning used by Ant Design fixed columns.
        position: style?.position ?? 'relative',
      }}
      onClickCapture={(event) => {
        if (suppressClickRef.current) {
          event.stopPropagation();
          event.preventDefault();
          return;
        }
        onClickCapture?.(event);
      }}
      {...restProps}
    >
      {children}
      <span
        role="separator"
        aria-orientation="vertical"
        aria-label={ariaLabel}
        aria-valuemin={MIN_COLUMN_WIDTH}
        aria-valuemax={MAX_COLUMN_WIDTH}
        aria-valuenow={typeof currentWidth === 'number' ? Math.round(currentWidth) : undefined}
        tabIndex={0}
        title={ariaLabel}
        data-testid={`col-resize-handle-${resizeColumnKey}`}
        className="table-col-resize-handle"
        onMouseDown={(event) => {
          if (event.button !== 0) return;
          event.preventDefault();
          event.stopPropagation();
          startDrag(event.clientX);
        }}
        onTouchStart={(event) => {
          const touch = event.touches[0];
          if (!touch) return;
          event.stopPropagation();
          startDrag(touch.clientX);
        }}
        onClick={(event) => {
          event.stopPropagation();
        }}
        onDoubleClick={(event) => {
          event.stopPropagation();
          onResetWidth?.(resizeColumnKey);
        }}
        onKeyDown={handleKeyDown}
      />
    </th>
  );
};
