/**
 * Authoritative list of frontend page ComponentKeys bound to delivered routes.
 * Verified in CI against backend ModuleCatalog manifests.
 */
export const REGISTERED_COMPONENT_KEYS = [
  'DashboardPage',
  'ExpenseListPage',
  'ExpenseDetailPage',
  'PendingApprovalPage',
  'DepartmentsPage',
  'UsersPage',
  'RolesPage',
  'MenusPage',
  'AuditLogPage',
  'JobsPage',
  'DictionariesPage',
  'SettingsPage',
  'NotificationsPage',
  'AssetListPage',
] as const;
