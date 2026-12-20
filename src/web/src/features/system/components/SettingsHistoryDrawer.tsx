import React from 'react';
import { ReloadOutlined } from '@ant-design/icons';
import { Button, Drawer, Empty, Select, Space, Table, type TableColumnsType } from 'antd';
import { useI18n } from '@/shared/i18n';
import type { SettingRevisionDto } from '../types';

export interface SettingsHistoryDrawerProps {
  open: boolean;
  groupFilter?: string;
  groupOptions: Array<{ value: string; label: string }>;
  columns: TableColumnsType<SettingRevisionDto>;
  rows: SettingRevisionDto[];
  loading: boolean;
  refreshing: boolean;
  page: number;
  pageSize: number;
  total: number;
  onClose: () => void;
  onGroupFilterChange: (value?: string) => void;
  onReload: () => void;
  onPageChange: (page: number, pageSize: number) => void;
}

export const SettingsHistoryDrawer: React.FC<SettingsHistoryDrawerProps> = ({
  open,
  groupFilter,
  groupOptions,
  columns,
  rows,
  loading,
  refreshing,
  page,
  pageSize,
  total,
  onClose,
  onGroupFilterChange,
  onReload,
  onPageChange,
}) => {
  const { t } = useI18n();

  return (
    <Drawer
      open={open}
      title={t('system.settingsHistoryTitle')}
      size={860}
      destroyOnHidden
      onClose={onClose}
      extra={
        <Space>
          <Select
            allowClear
            placeholder={t('system.settingsHistoryFilterGroup')}
            style={{ width: 170 }}
            value={groupFilter}
            onChange={onGroupFilterChange}
            options={groupOptions}
          />
          <Button
            size="small"
            icon={<ReloadOutlined />}
            loading={refreshing}
            onClick={onReload}
          >
            {t('common.refresh')}
          </Button>
        </Space>
      }
    >
      <div data-testid="settings-history-drawer">
        <Table<SettingRevisionDto>
          rowKey="id"
          size="small"
          columns={columns}
          dataSource={rows}
          loading={loading}
          scroll={{ x: 'max-content' }}
          locale={{ emptyText: <Empty description={t('system.settingsHistoryEmpty')} /> }}
          pagination={{
            current: page,
            pageSize,
            total,
            showSizeChanger: true,
            showTotal: (count) => t('system.settingsHistoryTotal', { total: count }),
            onChange: onPageChange,
          }}
        />
      </div>
    </Drawer>
  );
};
