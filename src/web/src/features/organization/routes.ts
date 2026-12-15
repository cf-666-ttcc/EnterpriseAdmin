import { page } from '@/app/featureRoute';

export const organizationFeature = {
  routes: [
    page('/organization/departments', 'DepartmentsPage', 'departments.read', () => import('./DepartmentsPage'), {
      title: '部门管理',
    }),
    page('/organization/users', 'UsersPage', 'users.read', () => import('./UsersPage'), {
      title: '用户管理',
    }),
  ],
};
