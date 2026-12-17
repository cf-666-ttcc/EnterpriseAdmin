import React from 'react';
import { useAuth } from '@/app/AuthContext';
import { ForbiddenPage } from '@/app/ForbiddenPage';
import { ModuleDisabledPage } from '@/app/ModuleDisabledPage';
import { hasAccessibleRoutePattern } from '@/shared/navigation';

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
  fallback = <ForbiddenPage />,
  children,
}) => {
  const { status, accessibleRoutes, hasAnyPermission, isModuleEnabled } = useAuth();

  if (status !== 'authenticated') {
    return <>{fallback}</>;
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

  return allowed ? <>{children}</> : <>{fallback}</>;
};
