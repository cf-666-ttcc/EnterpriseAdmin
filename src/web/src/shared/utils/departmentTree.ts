import type { DepartmentNodeDto } from '@/api/types';

export interface FlatDepartmentOption {
  label: string;
  value: string;
  node: DepartmentNodeDto;
}

/** Flattens a department tree into indented Select options. */
export function flattenDepartments(
  nodes: DepartmentNodeDto[],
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
