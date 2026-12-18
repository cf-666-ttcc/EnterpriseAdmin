import React from 'react';
import { Button, Result } from 'antd';
import { PageContainer } from '@ant-design/pro-components/layout';
import { useNavigate } from 'react-router-dom';
import { useI18n } from '@/shared/i18n';

export const ForbiddenPage: React.FC = () => {
  const navigate = useNavigate();
  const { t } = useI18n();

  return (
    <PageContainer title={false}>
      <Result
        status="403"
        title="403"
        subTitle={t('shell.forbiddenSubTitle')}
        extra={
          <Button type="primary" onClick={() => navigate('/')}>
            {t('shell.backHome')}
          </Button>
        }
      />
    </PageContainer>
  );
};
