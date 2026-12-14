import { page } from '@/app/featureRoute';

export const organizationFeature = {
  routes: [
    page('/organization/departments', 'DepartmentsPage', 'departments.read', () => import('./DepartmentsPage')),
    page('/organization/users', 'UsersPage', 'users.read', () => import('./UsersPage')),
  ],
};
