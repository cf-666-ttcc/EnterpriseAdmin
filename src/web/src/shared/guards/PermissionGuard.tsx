import React from 'react';
import { useAuthAccess } from '@/app/providers/AuthContext';

export interface PermissionGuardProps {
  /** Required backend API permission code(s). */
  permission?: string | string[];
  /** Required database-configured UI button code(s). */
  button?: string | string[];
  /** When multiple codes are given within permission or button, require all (default) or any. */
  mode?: 'all' | 'any';
  fallback?: React.ReactNode;
  children: React.ReactNode;
}

/**
 * UI-level permission and DB button guard. Server-side authorization remains the source of truth.
 */
export const PermissionGuard: React.FC<PermissionGuardProps> = ({
  permission,
  button,
  mode = 'all',
  fallback = null,
  children,
}) => {
  const { hasPermission, hasAnyPermission, hasButton, hasAnyButton } = useAuthAccess();

  let permAllowed = true;
  if (permission !== undefined) {
    const codes = Array.isArray(permission) ? permission : [permission];
    permAllowed =
      mode === 'any' ? hasAnyPermission(codes) : codes.every((code) => hasPermission(code));
  }

  let buttonAllowed = true;
  if (button !== undefined) {
    const codes = Array.isArray(button) ? button : [button];
    buttonAllowed =
      mode === 'any' ? hasAnyButton(codes) : codes.every((code) => hasButton(code));
  }

  return permAllowed && buttonAllowed ? <>{children}</> : <>{fallback}</>;
};
