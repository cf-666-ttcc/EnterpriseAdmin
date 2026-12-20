import type { DepartmentNode } from '../types';
export { flattenDepartments } from '@/shared/utils/departmentTree';
export type { FlatDepartmentOption } from '@/shared/utils/departmentTree';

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
