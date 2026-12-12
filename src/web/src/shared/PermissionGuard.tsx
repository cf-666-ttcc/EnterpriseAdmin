import React from 'react';
import { useAuth } from '@/app/AuthContext';

export interface PermissionGuardProps {
  /** Required permission code(s). */
  permission: string | string[];
  /** When multiple permissions are given, require all (default) or any. */
  mode?: 'all' | 'any';
  fallback?: React.ReactNode;
  children: React.ReactNode;
}

/**
 * UI-level permission guard. Server-side authorization remains the source of truth.
 */
export const PermissionGuard: React.FC<PermissionGuardProps> = ({
  permission,
  mode = 'all',
  fallback = null,
  children,
}) => {
  const { hasPermission, hasAnyPermission } = useAuth();
  const codes = Array.isArray(permission) ? permission : [permission];
  const allowed =
    mode === 'any' ? hasAnyPermission(codes) : codes.every((code) => hasPermission(code));

  return allowed ? <>{children}</> : <>{fallback}</>;
};
