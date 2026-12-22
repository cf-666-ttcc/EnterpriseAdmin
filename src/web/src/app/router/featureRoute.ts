import { lazy, type ComponentType } from 'react';
import { isSafeInternalPath, matchRoutePattern, normalizePath } from '@/shared/utils/navigation';

export interface FeatureRouteMeta {
  /** Fallback display title for document title and breadcrumbs when route metadata is needed. */
  title?: string;
  /** Optional i18n key for route fallback title. */
  titleKey?: string;
  /** Optional F14 runtime module key owning this route (used to distinguish disabled module from 403). */
  moduleKey?: string;
  /** Sidebar menu path to highlight for hidden/detail sub-routes (e.g. `/expenses` for `/expenses/:id`). */
  activeMenuPath?: string;
  /** Whether this route is a detail/hidden route not shown directly in the sidebar. */
  hideInMenu?: boolean;
}

// The component key must be a named export of the lazy-loaded module.
export function page<K extends string>(
  path: string,
  componentKey: K,
  permissionCode: string | null,
  loadModule: () => Promise<Record<K, ComponentType>>,
  meta?: FeatureRouteMeta,
) {
  const load = async () => {
    const mod = await loadModule();
    const Component = mod?.[componentKey];
    if (typeof Component !== 'function') {
      throw new Error(`Route "${path}" is missing exported component "${componentKey}".`);
    }
    return { default: Component };
  };
  return { path, componentKey, permissionCode, meta, load, Page: lazy(load) };
}

export type FeatureRoute = ReturnType<typeof page>;

export interface DashboardShortcutSpec {
  path: string;
  name: string;
  nameKey?: string;
  iconKey: string;
  permissionCode?: string;
  moduleKey?: string;
}

export interface DashboardCardSpec {
  /** Stable card key persisted in F01 `home.cardOrder` and `home.hiddenCards`. */
  key: string;
  /** i18n key for card title (used in card customization and error boundary fallback). */
  titleKey: string;
  /** Optional F14 module key required for this card to mount and fetch data. */
  moduleKey?: string;
  /** Optional permission code required to mount this card. */
  requiredPermission?: string;
  /** Optional route path that must be accessible to mount this card. */
  targetPath?: string;
  /** Default sort order when user has no custom cardOrder. */
  defaultOrder: number;
  /** Lazy component loader returning `{ default: ComponentType }`. */
  load: () => Promise<{ default: ComponentType }>;
}

export interface FeatureAgentActionSpec {
  code: string;
  titleKey: string;
  routePattern: string;
  defaultAgentSlug?: string;
  prompt: string;
  requiredPermission?: string;
  autoSend?: boolean;
}

export interface FeatureAgentSpec {
  moduleKey: string;
  defaultAgentSlug?: string;
  quickActions?: FeatureAgentActionSpec[];
}

export interface Feature {
  routes: FeatureRoute[];
  jobLabels?: Record<string, string>;
  dashboardWidget?: () => Promise<{ default: ComponentType }>;
  dashboardCards?: DashboardCardSpec[];
  dashboardShortcuts?: DashboardShortcutSpec[];
  agent?: FeatureAgentSpec;
}

export interface RouteValidationIssue {
  code: 'INVALID_PATH' | 'DUPLICATE_PATH' | 'MISSING_COMPONENT_KEY' | 'DUPLICATE_COMPONENT_KEY' | 'MISSING_LOADER';
  target: string;
  message: string;
}

/**
 * Validates registered frontend feature routes for duplicates, invalid paths, and missing view loaders.
 */
export function validateFeatureRoutes(routes: readonly Pick<FeatureRoute, 'path' | 'componentKey' | 'load'>[]): RouteValidationIssue[] {
  const issues: RouteValidationIssue[] = [];
  const seenPaths = new Map<string, string>();
  const seenKeys = new Map<string, string>();

  for (const route of routes) {
    if (!isSafeInternalPath(route.path)) {
      issues.push({
        code: 'INVALID_PATH',
        target: route.path || route.componentKey,
        message: `Invalid route path "${route.path}".`,
      });
    } else {
      const normalized = normalizePath(route.path).toLowerCase();
      const existing = seenPaths.get(normalized);
      if (existing) {
        issues.push({
          code: 'DUPLICATE_PATH',
          target: route.path,
          message: `Duplicate route path "${route.path}" (already registered for "${existing}").`,
        });
      } else {
        seenPaths.set(normalized, route.componentKey);
      }
    }

    if (!route.componentKey || !route.componentKey.trim()) {
      issues.push({
        code: 'MISSING_COMPONENT_KEY',
        target: route.path,
        message: `Route "${route.path}" is missing componentKey.`,
      });
    } else {
      const existingPath = seenKeys.get(route.componentKey);
      if (existingPath) {
        issues.push({
          code: 'DUPLICATE_COMPONENT_KEY',
          target: route.componentKey,
          message: `Duplicate componentKey "${route.componentKey}" (already used by "${existingPath}").`,
        });
      } else {
        seenKeys.set(route.componentKey, route.path);
      }
    }

    if (typeof route.load !== 'function') {
      issues.push({
        code: 'MISSING_LOADER',
        target: route.path,
        message: `Route "${route.path}" is missing a lazy view loader.`,
      });
    }
  }

  return issues;
}

/**
 * Finds the best matching registered frontend feature route for a pathname.
 * Exact static paths take precedence over parameterized paths.
 */
export function findFeatureRoute(
  routes: readonly FeatureRoute[],
  pathname: string,
): FeatureRoute | undefined {
  const normPath = normalizePath(pathname);
  const exact = routes.find((r) => normalizePath(r.path) === normPath);
  if (exact) return exact;
  return routes.find((r) => matchRoutePattern(r.path, normPath));
}
