import type { MenuTreeNodeDto } from '../types';

type MenuTitle = (code: string, title: string) => string;

export const MENU_TYPE_TAG = {
  Directory: { label: 'permissions.typeDirectory', color: 'blue' },
  Menu: { label: 'permissions.typeMenu', color: 'green' },
  Button: { label: 'permissions.typeButton', color: 'orange' },
};

export interface FlatMenuOption {
  node: MenuTreeNodeDto;
  depth: number;
  label: string;
}

/**
 * Flattens a hierarchical MenuTreeNodeDto list into ordered rows with indentation labels.
 */
export function flattenMenuTree(
  nodes: readonly MenuTreeNodeDto[],
  translateTitle: MenuTitle,
  depth = 0,
): FlatMenuOption[] {
  const result: FlatMenuOption[] = [];
  for (const node of nodes) {
    const prefix = depth > 0 ? `${'\u3000'.repeat(depth)}└ ` : '';
    result.push({
      node,
      depth,
      label: `${prefix}${translateTitle(node.code, node.title)} (${node.code})`,
    });
    if (node.children.length > 0) {
      result.push(...flattenMenuTree(node.children, translateTitle, depth + 1));
    }
  }
  return result;
}

/**
 * Indexes all menu nodes by ID in a single O(N) pass.
 */
export function indexMenuTree(
  nodes: readonly MenuTreeNodeDto[],
): Map<string, MenuTreeNodeDto> {
  const map = new Map<string, MenuTreeNodeDto>();
  const walk = (list: readonly MenuTreeNodeDto[]) => {
    for (const node of list) {
      map.set(node.id, node);
      if (node.children.length > 0) {
        walk(node.children);
      }
    }
  };
  walk(nodes);
  return map;
}

/**
 * Collects a node's ID along with all of its descendant IDs.
 */
export function collectSubtreeIds(node: MenuTreeNodeDto): string[] {
  const ids: string[] = [node.id];
  for (const child of node.children) {
    ids.push(...collectSubtreeIds(child));
  }
  return ids;
}

/** Builds all-menu and subtree indexes in one post-order traversal. */
export function indexMenuSubtrees(
  nodes: readonly MenuTreeNodeDto[],
): { allIds: string[]; subtreeIdsById: Map<string, string[]> } {
  const allIds: string[] = [];
  const subtreeIdsById = new Map<string, string[]>();

  const visit = (node: MenuTreeNodeDto): string[] => {
    allIds.push(node.id);
    const ids = [node.id];
    for (const child of node.children) ids.push(...visit(child));
    subtreeIdsById.set(node.id, ids);
    return ids;
  };

  for (const node of nodes) visit(node);
  return { allIds, subtreeIdsById };
}

/**
 * Collects all IDs across the entire tree.
 */
export function collectAllMenuIds(nodes: readonly MenuTreeNodeDto[]): string[] {
  const ids: string[] = [];
  const walk = (list: readonly MenuTreeNodeDto[]) => {
    for (const node of list) {
      ids.push(node.id);
      if (node.children.length > 0) {
        walk(node.children);
      }
    }
  };
  walk(nodes);
  return ids;
}

/**
 * Collects all ancestor IDs from a node's parent up to the root.
 */
export function collectAncestorIds(
  id: string,
  byId: ReadonlyMap<string, MenuTreeNodeDto>,
): string[] {
  const ancestors: string[] = [];
  const visited = new Set<string>([id]);
  let cursor = byId.get(id)?.parentId ?? null;
  while (cursor && !visited.has(cursor)) {
    visited.add(cursor);
    ancestors.push(cursor);
    cursor = byId.get(cursor)?.parentId ?? null;
  }
  return ancestors;
}

/**
 * Filters a menu tree by keyword (title, code, path, permissionCode), retaining matching branches.
 */
export function filterMenuTree(
  nodes: readonly MenuTreeNodeDto[],
  rawKeyword: string,
  translateTitle: MenuTitle,
): MenuTreeNodeDto[] {
  const kw = rawKeyword.trim().toLowerCase();
  if (!kw) return [...nodes];

  const filterList = (list: readonly MenuTreeNodeDto[]): MenuTreeNodeDto[] => {
    const out: MenuTreeNodeDto[] = [];
    for (const node of list) {
      const matchedChildren = filterList(node.children);
      const selfMatches =
        translateTitle(node.code, node.title).toLowerCase().includes(kw) ||
        node.title.toLowerCase().includes(kw) ||
        node.code.toLowerCase().includes(kw) ||
        (node.path?.toLowerCase().includes(kw) ?? false) ||
        (node.permissionCode?.toLowerCase().includes(kw) ?? false);

      if (selfMatches || matchedChildren.length > 0) {
        out.push({
          ...node,
          children: matchedChildren,
        });
      }
    }
    return out;
  };

  return filterList(nodes);
}
