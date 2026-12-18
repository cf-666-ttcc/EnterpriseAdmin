import { page } from '@/app/router/featureRoute';

export const organizationFeature = {
  jobLabels: {
    'positions.import': '岗位导入',
    'positions.errors': '岗位错误报告',
    'positions.export': '岗位导出',
    'transfers.scheduled_positions_export': '定时岗位导出',
  },
  routes: [
    page('/organization/departments', 'DepartmentsPage', 'departments.read', () => import('./pages/DepartmentsPage'), {
      title: '部门管理',
    }),
    page('/organization/positions', 'PositionsPage', 'positions.read', () => import('./pages/PositionsPage'), {
      title: '岗位管理',
    }),
    page('/organization/users', 'UsersPage', 'users.read', () => import('./pages/UsersPage'), {
      title: '用户管理',
    }),
  ],
};
