import { lazy, type ComponentType } from 'react';

// The component key must be a named export of the lazy-loaded module.
export function page<K extends string>(
  path: string,
  componentKey: K,
  permissionCode: string | null,
  loadModule: () => Promise<Record<K, ComponentType>>,
) {
  const load = async () => ({ default: (await loadModule())[componentKey] });
  return { path, componentKey, permissionCode, load, Page: lazy(load) };
}

export interface Feature {
  routes: ReturnType<typeof page>[];
  jobLabels?: Record<string, string>;
}
