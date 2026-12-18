import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { SortableList } from '@/shared/components/SortableList';

interface DemoItem {
  id: string;
  label: string;
  group: 'a' | 'b';
}

const ITEMS: DemoItem[] = [
  { id: 'one', label: 'First', group: 'a' },
  { id: 'two', label: 'Second', group: 'a' },
  { id: 'three', label: 'Third', group: 'b' },
];

describe('SortableList (@dnd-kit)', () => {
  const originalGetBoundingClientRect = HTMLElement.prototype.getBoundingClientRect;

  beforeEach(() => {
    // jsdom reports zero-sized rects by default; assign distinct vertical rects per sortable row
    HTMLElement.prototype.getBoundingClientRect = function () {
      const rowIndexAttr = this.dataset?.testid;
      const idx =
        rowIndexAttr === 'row-one'
          ? 0
          : rowIndexAttr === 'row-two'
            ? 1
            : rowIndexAttr === 'row-three'
              ? 2
              : -1;
      if (idx >= 0) {
        const top = idx * 40;
        return {
          x: 0,
          y: top,
          top,
          left: 0,
          width: 240,
          height: 36,
          right: 240,
          bottom: top + 36,
          toJSON: () => ({}),
        } as DOMRect;
      }
      // Walk up or check children so SortableRow wrapper gets the row's vertical coordinates
      const child = this.querySelector?.('[data-testid^="row-"]') as HTMLElement | null;
      if (child) {
        return child.getBoundingClientRect();
      }
      return originalGetBoundingClientRect.call(this);
    };
  });

  afterEach(() => {
    HTMLElement.prototype.getBoundingClientRect = originalGetBoundingClientRect;
  });

  it('renders accessible sortable handles and reorders items via keyboard Space + ArrowDown + Space', async () => {
    const user = userEvent.setup({ delay: null });
    const onReorder = vi.fn();

    render(
      <SortableList
        items={ITEMS}
        getId={(item) => item.id}
        getDragLabel={(item) => `Reorder ${item.label}`}
        onReorder={onReorder}
        renderRow={(item, _idx, dragHandle) => (
          <div data-testid={`row-${item.id}`}>
            {dragHandle}
            <span>{item.label}</span>
          </div>
        )}
      />,
    );

    const firstHandle = screen.getByRole('button', { name: 'Reorder First' });
    expect(firstHandle).toHaveAttribute('aria-roledescription', 'sortable');

    firstHandle.focus();
    await user.keyboard(' ');
    await user.keyboard('{ArrowDown}');
    await user.keyboard(' ');

    expect(onReorder).toHaveBeenCalledWith('one', 'two');
  });

  it('prevents reordering when canReorder returns false', async () => {
    const user = userEvent.setup({ delay: null });
    const onReorder = vi.fn();

    render(
      <SortableList
        items={ITEMS}
        getId={(item) => item.id}
        getDragLabel={(item) => `Reorder ${item.label}`}
        canReorder={(a, b) => {
          const itemA = ITEMS.find((i) => i.id === a);
          const itemB = ITEMS.find((i) => i.id === b);
          return Boolean(itemA && itemB && itemA.group === itemB.group);
        }}
        onReorder={onReorder}
        renderRow={(item, _idx, dragHandle) => (
          <div data-testid={`row-${item.id}`}>
            {dragHandle}
            <span>{item.label}</span>
          </div>
        )}
      />,
    );

    const secondHandle = screen.getByRole('button', { name: 'Reorder Second' });
    secondHandle.focus();
    await user.keyboard(' ');
    await user.keyboard('{ArrowDown}');
    await user.keyboard(' ');

    expect(onReorder).not.toHaveBeenCalled();
  });
});
