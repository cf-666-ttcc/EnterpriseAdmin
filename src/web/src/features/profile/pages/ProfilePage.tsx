import React, { useState } from 'react';
import { PageContainer } from '@ant-design/pro-components/layout';
import { ProCard } from '@ant-design/pro-components/card';
import { Button, Col, Descriptions, Empty, Row, Skeleton, Space, Tabs, Tag, Typography } from 'antd';
import { KeyOutlined, ReloadOutlined } from '@ant-design/icons';
import { useQuery } from '@tanstack/react-query';
import { useAuth } from '@/app/providers/AuthContext';
import { useDisplayFormat, useUserPreferences } from '@/app/providers/UserPreferencesContext';
import { ChangePasswordModal } from '@/features/auth/components/ChangePasswordModal';
import { useI18n } from '@/shared/i18n';
import { profileApi } from '../api';
import { profileKeys } from '../api/queryKeys';
import { ProfileAvatarCard } from '../components/ProfileAvatarCard';
import { ProfilePreferencesPanel } from '../components/ProfilePreferencesPanel';
import { ProfileSessionsPanel } from '../components/ProfileSessionsPanel';
import { ProfileLoginHistoryPanel } from '../components/ProfileLoginHistoryPanel';

export const ProfilePage: React.FC = () => {
  const { t } = useI18n();
  const { user, refreshUser } = useAuth();
  const { refetch: refetchPreferences } = useUserPreferences();
  const { formatDateTime: formatActiveDateTime } = useDisplayFormat();
  const [changePwdOpen, setChangePwdOpen] = useState(false);

  const profileQuery = useQuery({
    queryKey: [...profileKeys.detail, user?.id ?? 'anonymous'],
    queryFn: ({ signal }) => profileApi.getProfile(signal),
    enabled: Boolean(user?.id),
  });

  const profile = profileQuery.data;
  const userInitial = (profile?.displayName || user?.displayName || user?.userName || 'U')
    .slice(0, 1)
    .toUpperCase();

  return (
    <PageContainer
      title={<h1>{t('profile.title')}</h1>}
      content={t('profile.subtitle')}
      extra={
        <Space wrap>
          <Button icon={<KeyOutlined />} onClick={() => setChangePwdOpen(true)}>
            {t('shell.changePassword')}
          </Button>
          <Button
            icon={<ReloadOutlined />}
            onClick={() => {
              void profileQuery.refetch();
              void refetchPreferences();
            }}
            loading={profileQuery.isFetching}
          >
            {t('common.refresh')}
          </Button>
        </Space>
      }
    >
      <Row gutter={[24, 16]}>
        <Col xs={24} lg={9}>
          <div className="page-stack">
            <ProCard title={t('profile.basicInfo')}>
              {profileQuery.isLoading ? (
                <Skeleton active paragraph={{ rows: 5 }} />
              ) : profileQuery.isError ? (
                <Empty
                  image={Empty.PRESENTED_IMAGE_SIMPLE}
                  description={t('profile.loadError')}
                >
                  <Button size="small" onClick={() => void profileQuery.refetch()}>
                    {t('common.retry')}
                  </Button>
                </Empty>
              ) : (
                profile && (
                  <Descriptions column={1} size="small" bordered>
                    <Descriptions.Item label={t('profile.account')}>{profile.userName}</Descriptions.Item>
                    <Descriptions.Item label={t('profile.displayName')}>{profile.displayName}</Descriptions.Item>
                    <Descriptions.Item label={t('profile.email')}>{profile.email || '-'}</Descriptions.Item>
                    <Descriptions.Item label={t('profile.department')}>
                      {profile.departmentName || t('profile.noDepartment')}
                    </Descriptions.Item>
                    <Descriptions.Item label={t('profile.position')}>
                      {profile.positionName || t('profile.unassigned')}
                    </Descriptions.Item>
                    <Descriptions.Item label={t('profile.roles')}>
                      <Space size={4} wrap>
                        {profile.roles.length > 0 ? (
                          profile.roles.map((r) => (
                            <Tag key={r} color="blue">
                              {r}
                            </Tag>
                          ))
                        ) : (
                          <Typography.Text type="secondary">{t('shell.defaultRole')}</Typography.Text>
                        )}
                      </Space>
                    </Descriptions.Item>
                    <Descriptions.Item label={t('profile.createdAt')}>
                      {formatActiveDateTime(profile.createdAtUtc)}
                    </Descriptions.Item>
                  </Descriptions>
                )
              )}
            </ProCard>

            <ProfileAvatarCard
              profile={profile}
              isLoading={profileQuery.isLoading}
              userInitial={userInitial}
              userId={user?.id}
              onRefetchProfile={() => profileQuery.refetch()}
              onRefreshUser={refreshUser}
            />
          </div>
        </Col>

        <Col xs={24} lg={15}>
          <Tabs
            defaultActiveKey="preferences"
            items={[
              {
                key: 'preferences',
                label: t('profile.preferencesTab'),
                children: <ProfilePreferencesPanel />,
              },
              {
                key: 'sessions',
                label: t('profile.sessionsTab'),
                children: <ProfileSessionsPanel />,
              },
              {
                key: 'login-history',
                label: t('profile.loginHistoryTab'),
                children: <ProfileLoginHistoryPanel />,
              },
            ]}
          />
        </Col>
      </Row>

      <ChangePasswordModal open={changePwdOpen} onClose={() => setChangePwdOpen(false)} />
    </PageContainer>
  );
};
