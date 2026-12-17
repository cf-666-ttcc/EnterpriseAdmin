import { page } from '@/app/featureRoute';

export const permissionsFeature = {
  routes: [
    page('/permissions/roles', 'RolesPage', 'roles.read', () => import('./RolesPage'), {
      title: '角色与权限',
    }),
    page('/permissions/menus', 'MenusPage', 'menus.read', () => import('./MenusPage'), {
      title: '菜单与按钮管理',
    }),
  ],
};
