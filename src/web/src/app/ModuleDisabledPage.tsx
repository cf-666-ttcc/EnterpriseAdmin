import React from 'react';
import { Button, Result } from 'antd';
import { PageContainer } from '@ant-design/pro-components/layout';
import { useNavigate } from 'react-router-dom';
import { useI18n } from '@/shared/i18n';

export const ModuleDisabledPage: React.FC<{ moduleKey: string }> = ({ moduleKey }) => {
  const navigate = useNavigate();
  const { t } = useI18n();

  return (
    <PageContainer title={false}>
      <Result
        data-testid="module-disabled-page"
        status="warning"
        title={t('shell.moduleDisabledTitle')}
        subTitle={t('shell.moduleDisabledSubTitle', { module: moduleKey })}
        extra={
          <Button type="primary" onClick={() => navigate('/')}>
            {t('shell.backHome')}
          </Button>
        }
      />
    </PageContainer>
  );
};
