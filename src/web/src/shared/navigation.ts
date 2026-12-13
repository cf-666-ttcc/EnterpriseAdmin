import type { AccessibleRouteDto, UserMenuNodeDto } from '@/api/types';

/**
 * Validates that a navigation link is a safe same-origin relative path (prevents open redirects).
 */
export function isSafeInternalPath(url: string | null | undefined): url is string {
  if (!url) return false;
  return url.startsWith('/') && !url.startsWith('//') && !url.startsWith('/\\');
}

function normalizePath(path: string): string {
  if (!path || path === '/') return '/';
  return path.endsWith('/') ? path.slice(0, -1) : path;
}

/**
 * Matches a route pattern (e.g. `/expenses/:id`) against a concrete pathname (e.g. `/expenses/42`).
 */
export function matchRoutePattern(pattern: string, pathname: string): boolean {
  const normPattern = normalizePath(pattern);
  const normPath = normalizePath(pathname);
  if (normPattern === normPath) return true;

  const patternSegs = normPattern.split('/').filter(Boolean);
  const pathSegs = normPath.split('/').filter(Boolean);
  if (patternSegs.length !== pathSegs.length) return false;

  for (let i = 0; i < patternSegs.length; i += 1) {
    const pSeg = patternSegs[i];
    const pathSeg = pathSegs[i];
    if (!pSeg || !pathSeg) return false;
    if (pSeg.startsWith(':')) {
      continue;
    }
    if (pSeg !== pathSeg) return false;
  }
  return true;
}

/**
 * Finds the best matching authorized DB route for a concrete pathname.
 * Exact static matches always take precedence over parameterized patterns (e.g. `/expenses/pending` over `/expenses/:id`).
 */
export function findAccessibleRoute(
  routes: readonly AccessibleRouteDto[],
  pathname: string,
): AccessibleRouteDto | undefined {
  const normPath = normalizePath(pathname);
  const exact = routes.find((r) => normalizePath(r.path) === normPath);
  if (exact) return exact;
  return routes.find((r) => matchRoutePattern(r.path, normPath));
}

export interface MenuSelectionResult {
  selectedKeys: string[];
  openKeys: string[];
}

/**
 * Resolves the active sidebar item key and ancestor Directory keys for a pathname in a single DFS pass.
 */
export function resolveMenuSelection(
  menus: readonly UserMenuNodeDto[],
  pathname: string,
): MenuSelectionResult {
  const normPath = normalizePath(pathname);
  const state: { bestMatch: { key: string; openKeys: string[]; score: number } | null } = {
    bestMatch: null,
  };

  const visit = (nodes: readonly UserMenuNodeDto[], ancestors: string[]) => {
    for (const node of nodes) {
      const nodeKey = node.path ? normalizePath(node.path) : node.code;

      if (node.path) {
        const nodePath = normalizePath(node.path);
        if (nodePath === normPath) {
          state.bestMatch = { key: nodeKey, openKeys: ancestors, score: 10_000 + nodePath.length };
        } else if (
          nodePath !== '/' &&
          normPath.startsWith(`${nodePath}/`) &&
          (!state.bestMatch || nodePath.length > state.bestMatch.score)
        ) {
          state.bestMatch = { key: nodeKey, openKeys: ancestors, score: nodePath.length };
        }
      }

      if (node.children.length > 0) {
        visit(node.children, [...ancestors, nodeKey]);
      }
    }
  };

  visit(menus, []);

  return state.bestMatch
    ? { selectedKeys: [state.bestMatch.key], openKeys: state.bestMatch.openKeys }
    : { selectedKeys: [], openKeys: [] };
}

export interface BreadcrumbTrailItem {
  title: string;
  path?: string;
}

/**
 * Builds dynamic breadcrumbs purely from DB-configured accessible routes and sidebar menus.
 */
export function buildBreadcrumbTrail(
  routes: readonly AccessibleRouteDto[],
  pathname: string,
): BreadcrumbTrailItem[] {
  const normPath = normalizePath(pathname);
  const trail: BreadcrumbTrailItem[] = [{ title: '工作台', path: '/' }];
  if (normPath === '/') {
    return [{ title: '工作台' }];
  }

  const matched = findAccessibleRoute(routes, normPath);
  if (!matched) {
    return trail;
  }

  // Build title -> path lookup for linkable parent menus
  const titleToPath = new Map<string, string>();
  for (const r of routes) {
    if (!r.path.includes(':')) {
      titleToPath.set(r.title, r.path);
    }
  }

  for (const parentTitle of matched.parentTitles) {
    const parentPath = titleToPath.get(parentTitle);
    trail.push({ title: parentTitle, path: parentPath });
  }

  trail.push({ title: matched.title });
  return trail;
}
