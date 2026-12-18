import type { AccessibleRouteDto, UserMenuNodeDto } from '@/api/types';

/**
 * Validates that a navigation link is a safe same-origin relative path (prevents open redirects).
 */
export function isSafeInternalPath(url: string | null | undefined): url is string {
  if (!url || typeof url !== 'string') return false;
  if (/[\r\n\t\0]/.test(url)) return false;
  return url.startsWith('/') && !url.startsWith('//') && !url.startsWith('/\\');
}

/**
 * Validates that a post-login return URL is a safe internal path and not the login route itself.
 */
export function isSafeReturnPath(url: string | null | undefined): url is string {
  if (!isSafeInternalPath(url)) return false;
  const pathname = normalizePath(url.split(/[?#]/, 1)[0] ?? '');
  return (
    pathname !== '/login' &&
    !pathname.startsWith('/login/') &&
    pathname !== '/force-change-password' &&
    !pathname.startsWith('/force-change-password/') &&
    pathname !== '/setup' &&
    !pathname.startsWith('/setup/') &&
    pathname !== '/maintenance' &&
    !pathname.startsWith('/maintenance/')
  );
}

export function normalizePath(path: string): string {
  if (!path || path === '/') return '/';
  const trimmed = path.trim();
  if (!trimmed || trimmed === '/') return '/';
  return trimmed.endsWith('/') ? trimmed.slice(0, -1) : trimmed;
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
 * Checks whether an exact registered route pattern (e.g. `/expenses/pending` or `/expenses/:id`)
 * is present in the user's authorized DB routes, preventing parameterized routes like `/expenses/:id`
 * from accidentally authorizing sibling static routes like `/expenses/pending`.
 */
export function hasAccessibleRoutePattern(
  routes: readonly AccessibleRouteDto[],
  routePattern: string,
): boolean {
  const normPattern = normalizePath(routePattern);
  return routes.some((r) => isSafeInternalPath(r?.path) && normalizePath(r.path) === normPattern);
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
  const validRoutes = routes.filter((r) => isSafeInternalPath(r?.path));
  const exact = validRoutes.find((r) => normalizePath(r.path) === normPath);
  if (exact) return exact;
  return validRoutes.find((r) => matchRoutePattern(r.path, normPath));
}

export interface MenuSelectionResult {
  selectedKeys: string[];
  openKeys: string[];
}

/**
 * Resolves the active sidebar item key and ancestor Directory keys for a pathname in a single DFS pass.
 * Safely skips malformed menu nodes so one bad DB menu config cannot crash navigation.
 */
export function resolveMenuSelection(
  menus: readonly UserMenuNodeDto[],
  pathname: string,
  activeMenuPathHint?: string,
): MenuSelectionResult {
  const targetPath = normalizePath(
    activeMenuPathHint && isSafeInternalPath(activeMenuPathHint) ? activeMenuPathHint : pathname,
  );
  const state: { bestMatch: { key: string; openKeys: string[]; score: number } | null } = {
    bestMatch: null,
  };

  const visit = (nodes: readonly UserMenuNodeDto[], ancestors: string[]) => {
    if (!Array.isArray(nodes)) return;
    for (const node of nodes) {
      if (!node || typeof node !== 'object') continue;
      const safePath = isSafeInternalPath(node.path) ? normalizePath(node.path) : undefined;
      const nodeKey = safePath ?? (typeof node.code === 'string' && node.code ? node.code : '');
      if (!nodeKey) continue;

      if (safePath) {
        if (safePath === targetPath) {
          state.bestMatch = { key: nodeKey, openKeys: ancestors, score: 10_000 + safePath.length };
        } else if (
          safePath !== '/' &&
          targetPath.startsWith(`${safePath}/`) &&
          (!state.bestMatch || safePath.length > state.bestMatch.score)
        ) {
          state.bestMatch = { key: nodeKey, openKeys: ancestors, score: safePath.length };
        }
      }

      if (Array.isArray(node.children) && node.children.length > 0) {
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
 * Builds dynamic breadcrumbs from DB-configured accessible routes, with optional static metadata fallback.
 */
export function buildBreadcrumbTrail(
  routes: readonly AccessibleRouteDto[],
  pathname: string,
  fallbackTitle?: string,
): BreadcrumbTrailItem[] {
  const normPath = normalizePath(pathname);
  const trail: BreadcrumbTrailItem[] = [{ title: '工作台', path: '/' }];
  if (normPath === '/') {
    return [{ title: '工作台' }];
  }

  const matched = findAccessibleRoute(routes, normPath);
  if (!matched) {
    if (fallbackTitle) {
      trail.push({ title: fallbackTitle });
    }
    return trail;
  }

  // Build title -> path lookup for linkable parent menus
  const titleToPath = new Map<string, string>();
  for (const r of routes) {
    if (isSafeInternalPath(r?.path) && !r.path.includes(':')) {
      titleToPath.set(r.title, r.path);
    }
  }

  for (const parentTitle of matched.parentTitles ?? []) {
    const parentPath = titleToPath.get(parentTitle);
    trail.push({ title: parentTitle, path: parentPath });
  }

  trail.push({ title: matched.title });
  return trail;
}

/**
 * Resolves the display title for a pathname from authorized routes or registered route metadata.
 */
export function resolvePageTitle(
  routes: readonly AccessibleRouteDto[],
  pathname: string,
  fallbackTitle?: string,
): string | undefined {
  const matched = findAccessibleRoute(routes, pathname);
  return matched?.title || fallbackTitle;
}
