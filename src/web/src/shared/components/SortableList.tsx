import React from 'react';
import {
  DndContext,
  KeyboardSensor,
  PointerSensor,
  closestCenter,
  useSensor,
  useSensors,
  type DragEndEvent,
} from '@dnd-kit/core';
import {
  SortableContext,
  sortableKeyboardCoordinates,
  useSortable,
  verticalListSortingStrategy,
} from '@dnd-kit/sortable';
import { CSS } from '@dnd-kit/utilities';
import { HolderOutlined } from '@ant-design/icons';

export interface SortableListProps<T> {
  items: readonly T[];
  getId: (item: T) => string;
  getDragLabel: (item: T) => string;
  onReorder: (activeId: string, overId: string) => void;
  canReorder?: (activeId: string, overId: string) => boolean;
  gap?: number;
  renderRow: (
    item: T,
    index: number,
    dragHandle: React.ReactNode,
  ) => React.ReactNode;
}

interface SortableRowProps<T> {
  id: string;
  item: T;
  index: number;
  dragLabel: string;
  renderRow: SortableListProps<T>['renderRow'];
}

function SortableRow<T>({
  id,
  item,
  index,
  dragLabel,
  renderRow,
}: SortableRowProps<T>) {
  const {
    attributes,
    listeners,
    setNodeRef,
    setActivatorNodeRef,
    transform,
    transition,
    isDragging,
  } = useSortable({ id });

  const style: React.CSSProperties = {
    transform: CSS.Transform.toString(transform),
    transition,
    opacity: isDragging ? 0.6 : 1,
    position: isDragging ? 'relative' : undefined,
    zIndex: isDragging ? 1 : undefined,
  };

  const dragHandle = (
    <button
      ref={setActivatorNodeRef}
      type="button"
      className="icon-plain-button drag-handle-button"
      aria-label={dragLabel}
      style={{ cursor: isDragging ? 'grabbing' : 'grab', touchAction: 'none' }}
      {...attributes}
      {...listeners}
    >
      <HolderOutlined style={{ fontSize: 13, opacity: 0.55 }} />
    </button>
  );

  return (
    <div ref={setNodeRef} style={style}>
      {renderRow(item, index, dragHandle)}
    </div>
  );
}

/**
 * Accessible vertical sortable list powered by `@dnd-kit/core` and `@dnd-kit/sortable`
 * with Pointer and Keyboard sensors. Designed to pair with explicit Up/Down buttons.
 */
export function SortableList<T>({
  items,
  getId,
  getDragLabel,
  onReorder,
  canReorder,
  gap = 6,
  renderRow,
}: SortableListProps<T>) {
  const sensors = useSensors(
    useSensor(PointerSensor, { activationConstraint: { distance: 4 } }),
    useSensor(KeyboardSensor, { coordinateGetter: sortableKeyboardCoordinates }),
  );

  const ids = items.map(getId);

  const handleDragEnd = (event: DragEndEvent) => {
    const { active, over } = event;
    if (!over || active.id === over.id) return;
    const activeId = String(active.id);
    const overId = String(over.id);
    if (canReorder && !canReorder(activeId, overId)) return;
    onReorder(activeId, overId);
  };

  return (
    <DndContext
      sensors={sensors}
      collisionDetection={closestCenter}
      onDragEnd={handleDragEnd}
    >
      <SortableContext items={ids} strategy={verticalListSortingStrategy}>
        <div style={{ display: 'flex', flexDirection: 'column', gap, width: '100%' }}>
          {items.map((item, index) => {
            const id = getId(item);
            return (
              <SortableRow
                key={id}
                id={id}
                item={item}
                index={index}
                dragLabel={getDragLabel(item)}
                renderRow={renderRow}
              />
            );
          })}
        </div>
      </SortableContext>
    </DndContext>
  );
}
