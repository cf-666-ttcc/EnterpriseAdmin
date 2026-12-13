import type { DepartmentNode } from '@/api/types';

export interface FlatDepartmentOption {
  label: string;
  value: string;
  node: DepartmentNode;
}

/**
 * Flattens a department tree into indented Select options.
 */
export function flattenDepartments(
  nodes: DepartmentNode[],
  options?: { includeCode?: boolean; prefix?: string },
): FlatDepartmentOption[] {
  const includeCode = options?.includeCode ?? false;
  const prefix = options?.prefix ?? '';
  const result: FlatDepartmentOption[] = [];

  for (const node of nodes) {
    const label = includeCode ? `${prefix}${node.name} (${node.code})` : `${prefix}${node.name}`;
    result.push({ label, value: node.id, node });
    if (node.children?.length) {
      result.push(
        ...flattenDepartments(node.children, {
          includeCode,
          prefix: `${prefix}\u3000`,
        }),
      );
    }
  }

  return result;
}

/**
 * Collects the target department ID and all of its descendant department IDs (cycle-safe)
 * to prevent selecting self or descendants as a new parent department.
 */
export function collectSubtreeIds(nodes: DepartmentNode[], targetId: string): Set<string> {
  const result = new Set<string>();

  const collectAll = (node: DepartmentNode) => {
    if (result.has(node.id)) return;
    result.add(node.id);
    for (const child of node.children ?? []) {
      collectAll(child);
    }
  };

  const search = (list: DepartmentNode[]): boolean => {
    for (const node of list) {
      if (node.id === targetId) {
        collectAll(node);
        return true;
      }
      if (node.children?.length && search(node.children)) {
        return true;
      }
    }
    return false;
  };

  search(nodes);
  return result;
}
