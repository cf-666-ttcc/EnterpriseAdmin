import React from 'react';
import { useAuth } from '@/app/AuthContext';
import { ForbiddenPage } from '@/app/ForbiddenPage';

export interface MenuRouteGuardProps {
  /** Route path pattern registered in the database `menus` table (e.g. `/expenses` or `/expenses/:id`). */
  path: string;
  /** Optional fallback permission codes if the database menu catalog is empty. */
  fallbackPermissions?: string[];
  fallback?: React.ReactNode;
  children: React.ReactNode;
}

/**
 * Route-level guard backed by database-configured user menus & accessible routes.
 */
export const MenuRouteGuard: React.FC<MenuRouteGuardProps> = ({
  path,
  fallbackPermissions,
  fallback = <ForbiddenPage />,
  children,
}) => {
  const { accessibleRoutes, hasMenuPath, hasAnyPermission } = useAuth();

  const allowed =
    accessibleRoutes.length > 0
      ? hasMenuPath(path)
      : fallbackPermissions
        ? hasAnyPermission(fallbackPermissions)
        : true;

  return allowed ? <>{children}</> : <>{fallback}</>;
};
