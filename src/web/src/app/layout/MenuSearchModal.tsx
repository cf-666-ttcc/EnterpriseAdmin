import React, { useEffect, useMemo, useRef, useState } from 'react';
import { Empty, Input, Modal, Tag, Typography, type InputRef } from 'antd';
import { SearchOutlined, StarFilled, StarOutlined } from '@ant-design/icons';
import { useNavigate } from 'react-router-dom';
import type { AccessibleRouteDto, UserMenuNodeDto } from '@/api/types';
import { isSafeInternalPath, normalizePath } from '@/shared/utils/navigation';
import { renderMenuIcon } from '@/shared/utils/iconRegistry';
import { useI18n } from '@/shared/i18n';

export interface SearchableMenuEntry {
  code: string;
  path: string;
  title: string;
  rawTitle: string;
  icon?: string | null;
  parents: string[];
}

// eslint-disable-next-line react-refresh/only-export-components
export function collectAccessibleMenuEntries(
  menus: readonly UserMenuNodeDto[],
  accessibleRoutes: readonly AccessibleRouteDto[],
  translateMenuTitle: (code: string | null | undefined, title: string) => string,
): SearchableMenuEntry[] {
  const entries: SearchableMenuEntry[] = [];
  const seenPaths = new Set<string>();

  const walk = (nodes: readonly UserMenuNodeDto[], parents: string[]) => {
    for (const node of nodes) {
      if (!node || typeof node !== 'object') continue;
      const displayTitle = translateMenuTitle(node.code, node.title);
      if (isSafeInternalPath(node.path) && !node.path.includes(':')) {
        const normPath = normalizePath(node.path);
        if (!seenPaths.has(normPath)) {
          seenPaths.add(normPath);
          entries.push({
            code: node.code,
            path: normPath,
            title: displayTitle,
            rawTitle: node.title,
            icon: node.icon,
            parents,
          });
        }
      }
      if (Array.isArray(node.children) && node.children.length > 0) {
        walk(node.children, [...parents, displayTitle]);
      }
    }
  };
  walk(menus, []);

  for (const route of accessibleRoutes) {
    if (!route?.isVisible || !isSafeInternalPath(route.path) || route.path.includes(':')) {
      continue;
    }
    const normPath = normalizePath(route.path);
    if (seenPaths.has(normPath)) continue;
    seenPaths.add(normPath);
    entries.push({
      code: route.code,
      path: normPath,
      title: translateMenuTitle(route.code, route.title),
      rawTitle: route.title,
      parents: route.parentTitles ?? [],
    });
  }

  return entries;
}

export interface MenuSearchModalProps {
  open: boolean;
  onClose: () => void;
  entries: readonly SearchableMenuEntry[];
  favorites: readonly string[];
  onToggleFavorite: (code: string) => void;
}

export const MenuSearchModal: React.FC<MenuSearchModalProps> = React.memo(({
  open,
  onClose,
  entries,
  favorites,
  onToggleFavorite,
}) => {
  const { t } = useI18n();
  const navigate = useNavigate();
  const [keyword, setKeyword] = useState('');
  const [activeIndex, setActiveIndex] = useState(0);
  const inputRef = useRef<InputRef | null>(null);
  const favoriteSet = useMemo(() => new Set(favorites), [favorites]);

  const filtered = useMemo(() => {
    if (!open) return [];
    const q = keyword.trim().toLowerCase();
    if (!q) return entries;
    return entries.filter(
      (item) =>
        item.title.toLowerCase().includes(q) ||
        item.rawTitle.toLowerCase().includes(q) ||
        item.path.toLowerCase().includes(q) ||
        item.parents.some((p) => p.toLowerCase().includes(q)),
    );
  }, [entries, keyword, open]);

  const boundedIndex = filtered.length > 0 ? Math.min(activeIndex, filtered.length - 1) : 0;

  useEffect(() => {
    if (!open) return;
    const timer = window.setTimeout(() => {
      inputRef.current?.focus();
    }, 40);
    return () => window.clearTimeout(timer);
  }, [open]);

  const handleClose = () => {
    setKeyword('');
    setActiveIndex(0);
    onClose();
  };

  const handleSelect = (item: SearchableMenuEntry) => {
    handleClose();
    navigate(item.path);
  };

  const handleKeyDown = (event: React.KeyboardEvent) => {
    if (event.key === 'ArrowDown') {
      event.preventDefault();
      if (filtered.length > 0) {
        setActiveIndex((prev) => (prev + 1) % filtered.length);
      }
    } else if (event.key === 'ArrowUp') {
      event.preventDefault();
      if (filtered.length > 0) {
        setActiveIndex((prev) => (prev - 1 + filtered.length) % filtered.length);
      }
    } else if (event.key === 'Enter') {
      const target = filtered[boundedIndex];
      if (target) {
        event.preventDefault();
        handleSelect(target);
      }
    }
  };

  return (
    <Modal
      open={open}
      onCancel={handleClose}
      footer={null}
      width={540}
      destroyOnHidden
      title={t('shell.menuSearchTrigger')}
      styles={{ body: { paddingTop: 12 } }}
    >
      <div onKeyDown={handleKeyDown} data-testid="menu-search-modal">
        <Input
          ref={inputRef}
          allowClear
          prefix={<SearchOutlined />}
          value={keyword}
          onChange={(e) => {
            setKeyword(e.target.value);
            setActiveIndex(0);
          }}
          placeholder={t('shell.menuSearchPlaceholder')}
          aria-label={t('shell.menuSearchTrigger')}
          data-testid="menu-search-input"
        />

        <div
          role="listbox"
          aria-label={t('shell.menuSearchTrigger')}
          style={{
            marginTop: 12,
            maxHeight: 340,
            overflowY: 'auto',
            display: 'flex',
            flexDirection: 'column',
            gap: 4,
          }}
        >
          {filtered.length === 0 ? (
            <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description={t('shell.menuSearchEmpty')} />
          ) : (
            filtered.map((item, idx) => {
              const isSelected = idx === boundedIndex;
              const isFav = favoriteSet.has(item.code);
              return (
                <div
                  key={item.code}
                  role="option"
                  aria-selected={isSelected}
                  data-testid={`menu-search-item-${item.code}`}
                  className={isSelected ? 'menu-search-item menu-search-item-active' : 'menu-search-item'}
                  onMouseEnter={() => setActiveIndex(idx)}
                  onClick={() => handleSelect(item)}
                >
                  <div style={{ display: 'flex', alignItems: 'center', gap: 10, minWidth: 0, flex: 1 }}>
                    {renderMenuIcon(item.icon)}
                    <div style={{ minWidth: 0, flex: 1 }}>
                      <div style={{ fontWeight: 500, overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>
                        {item.title}
                      </div>
                      <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                        {[...item.parents, item.path].filter(Boolean).join(' · ')}
                      </Typography.Text>
                    </div>
                  </div>
                  <div style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
                    <Tag style={{ marginInlineEnd: 0 }}>{item.path}</Tag>
                    {item.path !== '/' && (
                      <button
                        type="button"
                        className="icon-plain-button"
                        aria-label={isFav ? t('shell.favoriteRemove') : t('shell.favoriteAdd')}
                        aria-pressed={isFav}
                        data-testid={`menu-search-fav-${item.code}`}
                        onClick={(e) => {
                          e.stopPropagation();
                          onToggleFavorite(item.code);
                        }}
                      >
                        {isFav ? <StarFilled style={{ color: '#faad14' }} /> : <StarOutlined />}
                      </button>
                    )}
                  </div>
                </div>
              );
            })
          )}
        </div>
      </div>
    </Modal>
  );
});
