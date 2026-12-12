import React, { useMemo, useState } from 'react';
import {
  Avatar,
  Breadcrumb,
  Button,
  Dropdown,
  Layout,
  Menu,
  Space,
  Typography,
  theme,
} from 'antd';
import type { MenuProps } from 'antd';
import {
  ApartmentOutlined,
  AuditOutlined,
  BookOutlined,
  CloudSyncOutlined,
  DashboardOutlined,
  FileSearchOutlined,
  FileTextOutlined,
  KeyOutlined,
  LogoutOutlined,
  MenuFoldOutlined,
  MenuUnfoldOutlined,
  SafetyCertificateOutlined,
  SettingOutlined,
  TeamOutlined,
  UserOutlined,
} from '@ant-design/icons';
import { Link, Outlet, useLocation, useNavigate } from 'react-router-dom';
import { useAuth } from './AuthContext';
import { ChangePasswordModal } from '@/features/auth/ChangePasswordModal';
import { NotificationsPopover } from '@/features/notifications/NotificationsPopover';

const { Header, Sider, Content } = Layout;

interface NavItemConfig {
  key: string;
  label: string;
  icon: React.ReactNode;
  requiredPermission?: string;
}

const NAV_ITEMS: NavItemConfig[] = [
  { key: '/', label: '工作台', icon: <DashboardOutlined /> },
  { key: '/expenses', label: '费用申请', icon: <FileTextOutlined />, requiredPermission: 'expenses.read' },
  { key: '/expenses/pending', label: '待我审批', icon: <AuditOutlined />, requiredPermission: 'expenses.approve' },
  { key: '/jobs', label: '任务中心', icon: <CloudSyncOutlined /> },
  { key: '/organization/departments', label: '部门管理', icon: <ApartmentOutlined />, requiredPermission: 'departments.manage' },
  { key: '/organization/users', label: '用户管理', icon: <TeamOutlined />, requiredPermission: 'users.manage' },
  { key: '/permissions/roles', label: '角色与权限', icon: <SafetyCertificateOutlined />, requiredPermission: 'roles.manage' },
  { key: '/audit', label: '审计日志', icon: <FileSearchOutlined />, requiredPermission: 'audit.read' },
  { key: '/system/dictionaries', label: '数据字典', icon: <BookOutlined />, requiredPermission: 'dictionaries.manage' },
  { key: '/system/settings', label: '系统参数', icon: <SettingOutlined />, requiredPermission: 'settings.manage' },
];

const BREADCRUMB_LABELS: Record<string, string> = {
  expenses: '费用申请',
  pending: '待我审批',
  jobs: '任务中心',
  organization: '组织架构',
  departments: '部门管理',
  users: '用户管理',
  permissions: '权限中心',
  roles: '角色与权限',
  audit: '审计日志',
  system: '系统管理',
  dictionaries: '数据字典',
  settings: '系统参数',
  notifications: '站内通知',
  forbidden: '无权访问',
};

export const AdminLayout: React.FC = () => {
  const [collapsed, setCollapsed] = useState(false);
  const [changePwdOpen, setChangePwdOpen] = useState(false);
  const { user, hasPermission, logout } = useAuth();
  const location = useLocation();
  const navigate = useNavigate();
  const {
    token: { colorBgContainer, borderRadiusLG },
  } = theme.useToken();

  const visibleMenuItems = useMemo<MenuProps['items']>(
    () =>
      NAV_ITEMS.filter(
        (item) => !item.requiredPermission || hasPermission(item.requiredPermission),
      ).map((item) => ({
        key: item.key,
        icon: item.icon,
        label: item.label,
      })),
    [hasPermission],
  );

  const selectedKey = useMemo(() => {
    const exactMatch = NAV_ITEMS.find((item) => item.key === location.pathname);
    if (exactMatch) return exactMatch.key;
    if (location.pathname.startsWith('/expenses')) return '/expenses';
    return '/';
  }, [location.pathname]);

  const breadcrumbItems = useMemo(() => {
    const segments = location.pathname.split('/').filter(Boolean);
    const items: { title: React.ReactNode }[] = [{ title: <Link to="/">工作台</Link> }];
    let currentPath = '';
    segments.forEach((seg, idx) => {
      currentPath += `/${seg}`;
      const isLast = idx === segments.length - 1;
      const label =
        BREADCRUMB_LABELS[seg] ?? (segments[0] === 'expenses' && idx === 1 ? '申请详情' : seg);
      items.push({
        title: isLast ? label : <Link to={currentPath}>{label}</Link>,
      });
    });
    return items;
  }, [location.pathname]);

  const userMenuItems: MenuProps['items'] = [
    {
      key: 'profile',
      disabled: true,
      label: (
        <div style={{ padding: '4px 0' }}>
          <div style={{ fontWeight: 600 }}>{user?.displayName || user?.userName}</div>
          <Typography.Text type="secondary" style={{ fontSize: 12 }}>
            {user?.departmentName ? `${user.departmentName} · ` : ''}
            {user?.roles.join(', ') || '普通用户'}
          </Typography.Text>
        </div>
      ),
    },
    { type: 'divider' },
    {
      key: 'change-password',
      icon: <KeyOutlined />,
      label: '修改密码',
      onClick: () => setChangePwdOpen(true),
    },
    {
      key: 'logout',
      icon: <LogoutOutlined />,
      label: '退出登录',
      danger: true,
      onClick: () => {
        void logout();
      },
    },
  ];

  return (
    <Layout style={{ minHeight: '100vh' }}>
      <Sider
        collapsible
        collapsed={collapsed}
        onCollapse={setCollapsed}
        breakpoint="lg"
        collapsedWidth={64}
        width={220}
        trigger={null}
        style={{
          overflow: 'auto',
          height: '100vh',
          position: 'sticky',
          top: 0,
          left: 0,
        }}
      >
        <div
          style={{
            height: 56,
            display: 'flex',
            alignItems: 'center',
            justifyContent: collapsed ? 'center' : 'flex-start',
            padding: collapsed ? '0 8px' : '0 20px',
            color: '#fff',
            fontWeight: 600,
            fontSize: 16,
            whiteSpace: 'nowrap',
            overflow: 'hidden',
            borderBottom: '1px solid rgba(255,255,255,0.1)',
          }}
        >
          {collapsed ? 'EA' : '企业后台管理'}
        </div>
        <Menu
          theme="dark"
          mode="inline"
          selectedKeys={[selectedKey]}
          items={visibleMenuItems}
          onClick={({ key }) => navigate(key)}
        />
      </Sider>

      <Layout>
        <Header
          style={{
            padding: '0 20px',
            background: colorBgContainer,
            display: 'flex',
            alignItems: 'center',
            justifyContent: 'space-between',
            borderBottom: '1px solid #f0f0f0',
            position: 'sticky',
            top: 0,
            zIndex: 10,
            height: 56,
          }}
        >
          <Space size="middle">
            <Button
              type="text"
              aria-label={collapsed ? '展开侧边栏' : '收起侧边栏'}
              icon={collapsed ? <MenuUnfoldOutlined /> : <MenuFoldOutlined />}
              onClick={() => setCollapsed((prev) => !prev)}
            />
            <Breadcrumb items={breadcrumbItems} />
          </Space>

          <Space size="small">
            <NotificationsPopover />
            <Dropdown menu={{ items: userMenuItems }} placement="bottomRight" trigger={['click']}>
              <Button type="text" style={{ height: 40, padding: '0 8px' }}>
                <Space>
                  <Avatar size="small" icon={<UserOutlined />} />
                  <span>{user?.displayName || user?.userName}</span>
                </Space>
              </Button>
            </Dropdown>
          </Space>
        </Header>

        <Content
          style={{
            margin: '16px',
            padding: '20px',
            background: colorBgContainer,
            borderRadius: borderRadiusLG,
            minHeight: 'calc(100vh - 88px)',
          }}
        >
          <Outlet />
        </Content>
      </Layout>

      <ChangePasswordModal
        open={changePwdOpen}
        onClose={() => setChangePwdOpen(false)}
      />
    </Layout>
  );
};
