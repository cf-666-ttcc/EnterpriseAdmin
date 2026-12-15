import React from 'react';
import { useAuth } from '@/app/AuthContext';
import { ForbiddenPage } from '@/app/ForbiddenPage';
import { hasAccessibleRoutePattern } from '@/shared/navigation';

export interface MenuRouteGuardProps {
  /** Route path pattern registered in the database `menus` table (e.g. `/expenses` or `/expenses/:id`). */
  path: string;
  /** Optional fallback permission codes when the authenticated user has an empty DB menu catalog. */
  fallbackPermissions?: string[];
  fallback?: React.ReactNode;
  children: React.ReactNode;
}

/**
 * Route-level guard backed by database-configured user menus & accessible routes.
 * Distinguishes an authenticated empty-menu fallback from session/menu load failure.
 */
export const MenuRouteGuard: React.FC<MenuRouteGuardProps> = ({
  path,
  fallbackPermissions,
  fallback = <ForbiddenPage />,
  children,
}) => {
  const { status, accessibleRoutes, hasAnyPermission } = useAuth();

  if (status !== 'authenticated') {
    return <>{fallback}</>;
  }

  const allowed =
    accessibleRoutes.length > 0
      ? hasAccessibleRoutePattern(accessibleRoutes, path)
      : fallbackPermissions
        ? hasAnyPermission(fallbackPermissions)
        : true;

  return allowed ? <>{children}</> : <>{fallback}</>;
};
