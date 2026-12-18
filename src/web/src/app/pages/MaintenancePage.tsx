import React, { useState } from 'react';
import { App as AntdApp, Button, Result, Space } from 'antd';
import { LoginOutlined, ReloadOutlined, ToolOutlined } from '@ant-design/icons';
import { useLocation, useNavigate } from 'react-router-dom';
import { useQueryClient } from '@tanstack/react-query';
import { brandKeys, useSiteBrand } from '../providers/BrandContext';
import { openapiClient, unwrapOpenApi } from '@/api/openapiClient';
import type { PublicBrandDto } from '@/api/types';
import { useI18n } from '@/shared/i18n';

export const MaintenancePage: React.FC = () => {
  const { t } = useI18n();
  const { message } = AntdApp.useApp();
  const brand = useSiteBrand();
  const navigate = useNavigate();
  const location = useLocation();
  const qc = useQueryClient();
  const [checking, setChecking] = useState(false);

  const stateMessage = (location.state as { detail?: string } | null)?.detail;
  const displayMessage =
    stateMessage || brand.maintenanceMessage || t('shell.maintenanceDefaultMessage');

  const handleRecheck = async () => {
    setChecking(true);
    try {
      const fresh = await unwrapOpenApi<PublicBrandDto>(
        openapiClient.GET('/api/v1/settings/public', {}),
        'GET',
        { suppressGlobalError: true, suppressUnauthorizedHandler: true },
      );
      qc.setQueryData(brandKeys.public, fresh);
      if (!fresh.maintenanceModeEnabled) {
        navigate('/', { replace: true });
      } else {
        message.info(t('shell.maintenanceStillActive'));
      }
    } finally {
      setChecking(false);
    }
  };

  return (
    <div
      style={{
        display: 'flex',
        justifyContent: 'center',
        alignItems: 'center',
        minHeight: '100vh',
        padding: 24,
      }}
    >
      <Result
        icon={<ToolOutlined />}
        status="warning"
        title={t('shell.maintenanceTitle')}
        subTitle={displayMessage}
        extra={
          <Space>
            <Button
              type="primary"
              icon={<ReloadOutlined />}
              loading={checking}
              onClick={() => void handleRecheck()}
            >
              {t('shell.maintenanceRecheck')}
            </Button>
            <Button icon={<LoginOutlined />} onClick={() => navigate('/login', { replace: true })}>
              {t('shell.maintenanceAdminLogin')}
            </Button>
          </Space>
        }
      />
    </div>
  );
};
