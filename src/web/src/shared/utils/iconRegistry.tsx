import React from 'react';
import {
  AccountBookOutlined,
  AlertOutlined,
  ApartmentOutlined,
  AppstoreOutlined,
  AuditOutlined,
  BarChartOutlined,
  BellOutlined,
  BookOutlined,
  ClockCircleOutlined,
  CloudSyncOutlined,
  ClusterOutlined,
  ControlOutlined,
  DashboardOutlined,
  DatabaseOutlined,
  DeploymentUnitOutlined,
  FileOutlined,
  FileSearchOutlined,
  FileTextOutlined,
  FolderOpenOutlined,
  FolderOutlined,
  FormOutlined,
  IdcardOutlined,
  LaptopOutlined,
  LockOutlined,
  LoginOutlined,
  MenuOutlined,
  MonitorOutlined,
  PieChartOutlined,
  SafetyCertificateOutlined,
  ScheduleOutlined,
  SettingOutlined,
  ShopOutlined,
  TagsOutlined,
  TeamOutlined,
  ToolOutlined,
  UnorderedListOutlined,
} from '@ant-design/icons';

const ICON_COMPONENTS: Record<string, React.ComponentType> = {
  AccountBookOutlined,
  AlertOutlined,
  ApartmentOutlined,
  AppstoreOutlined,
  AuditOutlined,
  BarChartOutlined,
  BellOutlined,
  BookOutlined,
  ClockCircleOutlined,
  CloudSyncOutlined,
  ClusterOutlined,
  ControlOutlined,
  DashboardOutlined,
  DatabaseOutlined,
  DeploymentUnitOutlined,
  FileOutlined,
  FileSearchOutlined,
  FileTextOutlined,
  FolderOpenOutlined,
  FolderOutlined,
  FormOutlined,
  IdcardOutlined,
  LaptopOutlined,
  LockOutlined,
  LoginOutlined,
  MenuOutlined,
  MonitorOutlined,
  PieChartOutlined,
  SafetyCertificateOutlined,
  ScheduleOutlined,
  SettingOutlined,
  ShopOutlined,
  TagsOutlined,
  TeamOutlined,
  ToolOutlined,
  UnorderedListOutlined,
};

export const MENU_ICON_NAMES = Object.keys(ICON_COMPONENTS).sort();

/**
 * Renders an Ant Design icon from a database-stored icon name safely.
 */
export function renderMenuIcon(iconName?: string | null): React.ReactNode {
  if (!iconName) return null;
  const IconComp = ICON_COMPONENTS[iconName];
  return IconComp ? <IconComp /> : null;
}
