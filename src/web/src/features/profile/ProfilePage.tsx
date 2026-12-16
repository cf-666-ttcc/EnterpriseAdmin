import React, { useState } from 'react';
import { PageContainer } from '@ant-design/pro-components/layout';
import { ProCard } from '@ant-design/pro-components/card';
import { Alert, Button, Col, Descriptions, Row, Skeleton, Space, Tag, Typography } from 'antd';
import { KeyOutlined, ReloadOutlined } from '@ant-design/icons';
import { useQuery } from '@tanstack/react-query';
import { useAuth } from '@/app/AuthContext';
import { useDisplayFormat, useUserPreferences } from '@/app/UserPreferencesContext';
import { ChangePasswordModal } from '@/features/auth/ChangePasswordModal';
import { formatApiErrorDescription } from '@/shared/formErrors';
import { profileApi } from './api';
import { profileKeys } from './queryKeys';
import { ProfileAvatarCard } from './ProfileAvatarCard';
import { ProfilePreferencesPanel } from './ProfilePreferencesPanel';

export const ProfilePage: React.FC = () => {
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
      title={<h1>个人中心</h1>}
      content="查看本人资料，管理头像与跨设备同步的分组偏好；组织归属与角色变更由管理员维护"
      extra={
        <Space wrap>
          <Button icon={<KeyOutlined />} onClick={() => setChangePwdOpen(true)}>
            修改密码
          </Button>
          <Button
            icon={<ReloadOutlined />}
            onClick={() => {
              void profileQuery.refetch();
              void refetchPreferences();
            }}
            loading={profileQuery.isFetching}
          >
            刷新
          </Button>
        </Space>
      }
    >
      <Row gutter={[24, 16]}>
        <Col xs={24} lg={9}>
          <div className="page-stack">
            <ProCard title="基本资料">
              {profileQuery.isLoading ? (
                <Skeleton active paragraph={{ rows: 5 }} />
              ) : profileQuery.isError ? (
                <Alert
                  type="error"
                  showIcon
                  title="加载个人资料失败"
                  description={formatApiErrorDescription(profileQuery.error)}
                  action={
                    <Button size="small" onClick={() => void profileQuery.refetch()}>
                      重试
                    </Button>
                  }
                />
              ) : (
                profile && (
                  <Descriptions column={1} size="small" bordered>
                    <Descriptions.Item label="账号">{profile.userName}</Descriptions.Item>
                    <Descriptions.Item label="显示名">{profile.displayName}</Descriptions.Item>
                    <Descriptions.Item label="邮箱">{profile.email || '-'}</Descriptions.Item>
                    <Descriptions.Item label="主部门">
                      {profile.departmentName || '未分配部门'}
                    </Descriptions.Item>
                    <Descriptions.Item label="主岗位">
                      {profile.positionName || '未分配'}
                    </Descriptions.Item>
                    <Descriptions.Item label="角色">
                      <Space size={4} wrap>
                        {profile.roles.length > 0 ? (
                          profile.roles.map((r) => (
                            <Tag key={r} color="blue">
                              {r}
                            </Tag>
                          ))
                        ) : (
                          <Typography.Text type="secondary">普通用户</Typography.Text>
                        )}
                      </Space>
                    </Descriptions.Item>
                    <Descriptions.Item label="创建时间">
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
          <ProfilePreferencesPanel />
        </Col>
      </Row>

      <ChangePasswordModal open={changePwdOpen} onClose={() => setChangePwdOpen(false)} />
    </PageContainer>
  );
};
