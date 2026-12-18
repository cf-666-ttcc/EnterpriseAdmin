import React, { lazy } from 'react';
import { useAuth } from '@/app/providers/AuthContext';
import { hasAccessibleRoutePattern } from '@/shared/utils/navigation';

const ForbiddenPage = lazy(() =>
  import('@/app/pages/ForbiddenPage').then((m) => ({ default: m.ForbiddenPage })),
);
const ModuleDisabledPage = lazy(() =>
  import('@/app/pages/ModuleDisabledPage').then((m) => ({ default: m.ModuleDisabledPage })),
);

export interface MenuRouteGuardProps {
  /** Route path pattern registered in the database `menus` table (e.g. `/expenses` or `/expenses/:id`). */
  path: string;
  /** Optional F14 runtime module key owning this route. */
  moduleKey?: string;
  /** Optional fallback permission codes when the authenticated user has an empty DB menu catalog. */
  fallbackPermissions?: string[];
  fallback?: React.ReactNode;
  children: React.ReactNode;
}

/**
 * Route-level guard backed by F14 runtime module states and database-configured user menus.
 * Distinguishes disabled optional modules from 403 permission denial.
 */
export const MenuRouteGuard: React.FC<MenuRouteGuardProps> = ({
  path,
  moduleKey,
  fallbackPermissions,
  fallback,
  children,
}) => {
  const { status, accessibleRoutes, hasAnyPermission, isModuleEnabled } = useAuth();
  const deniedFallback = fallback ?? <ForbiddenPage />;

  if (status !== 'authenticated') {
    return <>{deniedFallback}</>;
  }

  if (moduleKey && !isModuleEnabled(moduleKey)) {
    return <ModuleDisabledPage moduleKey={moduleKey} />;
  }

  const allowed =
    accessibleRoutes.length > 0
      ? hasAccessibleRoutePattern(accessibleRoutes, path)
      : fallbackPermissions
        ? hasAnyPermission(fallbackPermissions)
        : true;

  return allowed ? <>{children}</> : <>{deniedFallback}</>;
};
