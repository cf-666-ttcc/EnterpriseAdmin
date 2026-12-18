import { page } from '@/app/router/featureRoute';

export const permissionsFeature = {
  routes: [
    page('/permissions/roles', 'RolesPage', 'roles.read', () => import('./pages/RolesPage'), {
      title: '角色与权限',
    }),
    page('/permissions/menus', 'MenusPage', 'menus.read', () => import('./pages/MenusPage'), {
      title: '菜单与按钮管理',
    }),
  ],
};
