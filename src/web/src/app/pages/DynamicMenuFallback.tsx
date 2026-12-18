import React from 'react';
import { Alert, Card, Descriptions, Tag, Typography } from 'antd';
import { PageContainer } from '@ant-design/pro-components/layout';
import { useLocation } from 'react-router-dom';
import { useAuth } from '../providers/AuthContext';
import { registeredComponentKeys } from '../router/features';
import { NotFoundPage } from './NotFoundPage';
import { findAccessibleRoute } from '@/shared/utils/navigation';
import { useI18n } from '@/shared/i18n';

export const DynamicMenuFallback: React.FC = () => {
  const { t, translateMenuTitle } = useI18n();
  const { accessibleRoutes } = useAuth();
  const location = useLocation();
  const matched = findAccessibleRoute(accessibleRoutes, location.pathname);

  if (!matched) {
    return <NotFoundPage />;
  }

  const hasMissingViewBinding =
    Boolean(matched.componentKey) && !registeredComponentKeys.has(matched.componentKey!);

  return (
    <PageContainer title={<h1>{translateMenuTitle(matched.code, matched.title)}</h1>}>
      <Card>
        {hasMissingViewBinding && (
          <Alert
            type="warning"
            showIcon
            style={{ marginBottom: 16 }}
            title={t('shell.missingViewTitle')}
            description={t('shell.missingViewDesc', { key: matched.componentKey })}
          />
        )}
        <Descriptions bordered size="small" column={1}>
          <Descriptions.Item label={t('shell.menuCode')}>
            <Tag color="blue">{matched.code}</Tag>
          </Descriptions.Item>
          <Descriptions.Item label={t('shell.routePath')}>{matched.path}</Descriptions.Item>
          <Descriptions.Item label={t('shell.boundComponent')}>
            {matched.componentKey ? (
              <Tag color={hasMissingViewBinding ? 'warning' : 'default'}>{matched.componentKey}</Tag>
            ) : (
              <Typography.Text type="secondary">{t('shell.unboundComponent')}</Typography.Text>
            )}
          </Descriptions.Item>
        </Descriptions>
        <Typography.Paragraph type="secondary" style={{ marginTop: 16, marginBottom: 0 }}>
          {hasMissingViewBinding ? t('shell.missingViewFooter') : t('shell.dynamicMenuFooter')}
        </Typography.Paragraph>
      </Card>
    </PageContainer>
  );
};
