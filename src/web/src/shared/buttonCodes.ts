/**
 * Built-in database-configured button codes seeded in `menus` table.
 * Pages use these constants with `hasButton(...)` / `<PermissionGuard button={...}>`
 * so disabling a button in Menu Management or revoking it on a Role hides it immediately.
 */
export const BUTTON_CODES = {
  EXPENSES_CREATE: 'btn.expenses.create',
  EXPENSES_EDIT: 'btn.expenses.edit',
  EXPENSES_SUBMIT: 'btn.expenses.submit',
  EXPENSES_WITHDRAW: 'btn.expenses.withdraw',
  EXPENSES_COPY: 'btn.expenses.copy',
  EXPENSES_EXPORT: 'btn.expenses.export',
  EXPENSES_APPROVE: 'btn.expenses.approve',
  EXPENSES_REJECT: 'btn.expenses.reject',

  DEPARTMENTS_CREATE: 'btn.departments.create',
  DEPARTMENTS_EDIT: 'btn.departments.edit',
  DEPARTMENTS_TOGGLE: 'btn.departments.toggle',

  USERS_CREATE: 'btn.users.create',
  USERS_EDIT: 'btn.users.edit',
  USERS_ASSIGN_ROLES: 'btn.users.assign_roles',
  USERS_TOGGLE: 'btn.users.toggle',

  ROLES_CREATE: 'btn.roles.create',
  ROLES_EDIT: 'btn.roles.edit',
  ROLES_GRANT: 'btn.roles.grant',

  MENUS_CREATE: 'btn.menus.create',
  MENUS_EDIT: 'btn.menus.edit',
  MENUS_DELETE: 'btn.menus.delete',

  DICTIONARIES_MANAGE: 'btn.dictionaries.manage',
  SETTINGS_SAVE: 'btn.settings.save',
} as const;
