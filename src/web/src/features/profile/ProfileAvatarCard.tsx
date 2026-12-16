import React, { useEffect, useRef, useState } from 'react';
import { ProCard } from '@ant-design/pro-components/card';
import { Alert, App as AntdApp, Avatar, Button, Skeleton, Space, Typography } from 'antd';
import {
  CheckOutlined,
  CloseOutlined,
  DeleteOutlined,
  UploadOutlined,
} from '@ant-design/icons';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { ApiError } from '@/api/client';
import { formatApiErrorDescription } from '@/shared/formErrors';
import { profileApi } from './api';
import { profileKeys } from './queryKeys';
import type { UserProfileDto } from './types';

const MAX_AVATAR_BYTES = 2 * 1024 * 1024;
const ALLOWED_AVATAR_TYPES = new Set(['image/png', 'image/jpeg']);

export interface ProfileAvatarCardProps {
  profile: UserProfileDto | undefined;
  isLoading: boolean;
  userInitial: string;
  userId: string | undefined;
  onRefetchProfile: () => Promise<unknown>;
  onRefreshUser: () => Promise<unknown>;
}

export const ProfileAvatarCard: React.FC<ProfileAvatarCardProps> = ({
  profile,
  isLoading,
  userInitial,
  userId,
  onRefetchProfile,
  onRefreshUser,
}) => {
  const { message } = AntdApp.useApp();
  const qc = useQueryClient();

  const [avatarError, setAvatarError] = useState<string | null>(null);
  const [avatarConflict, setAvatarConflict] = useState(false);
  const [pendingFileId, setPendingFileId] = useState<string | null>(null);
  const [pendingPreviewUrl, setPendingPreviewUrl] = useState<string | null>(null);
  const fileInputRef = useRef<HTMLInputElement | null>(null);
  const mountedRef = useRef(true);
  const uploadSeqRef = useRef(0);

  useEffect(() => {
    mountedRef.current = true;
    return () => {
      mountedRef.current = false;
    };
  }, []);

  // Clean up object URL when preview changes or unmounts
  useEffect(() => {
    return () => {
      if (pendingPreviewUrl) {
        URL.revokeObjectURL(pendingPreviewUrl);
      }
    };
  }, [pendingPreviewUrl]);

  const uploadAvatarMutation = useMutation({
    mutationFn: async ({ file, seq }: { file: File; seq: number }) => ({
      uploaded: await profileApi.uploadAvatarFile(file),
      file,
      seq,
    }),
    onSuccess: ({ uploaded, file, seq }) => {
      if (!mountedRef.current || seq !== uploadSeqRef.current) return;
      setAvatarError(null);
      setAvatarConflict(false);
      setPendingFileId(uploaded.id);
      const nextUrl = URL.createObjectURL(file);
      setPendingPreviewUrl(nextUrl);
      message.info('图片已暂存，请点击“保存头像”生效');
    },
    onError: (err, { seq }) => {
      if (!mountedRef.current || seq !== uploadSeqRef.current) return;
      setAvatarError(formatApiErrorDescription(err, '头像上传失败，旧头像保持不变'));
    },
  });

  const saveAvatarMutation = useMutation({
    mutationFn: async () => {
      if (!profile || !pendingFileId) {
        throw new Error('缺少待保存的头像文件');
      }
      return profileApi.updateAvatar({
        fileId: pendingFileId,
        rowVersion: profile.avatarRowVersion,
      });
    },
    onSuccess: async (updated) => {
      uploadSeqRef.current += 1;
      setAvatarError(null);
      setAvatarConflict(false);
      setPendingFileId(null);
      setPendingPreviewUrl(null);
      qc.setQueryData([...profileKeys.detail, userId ?? 'anonymous'], updated);
      await onRefreshUser();
      message.success('头像已更新');
    },
    onError: (err) => {
      if (err instanceof ApiError && err.status === 409) {
        setAvatarConflict(true);
      }
      setAvatarError(formatApiErrorDescription(err, '头像保存失败，旧头像保持不变'));
    },
  });

  const deleteAvatarMutation = useMutation({
    mutationFn: profileApi.deleteAvatar,
    onSuccess: async (updated) => {
      uploadSeqRef.current += 1;
      setAvatarError(null);
      setAvatarConflict(false);
      setPendingFileId(null);
      setPendingPreviewUrl(null);
      qc.setQueryData([...profileKeys.detail, userId ?? 'anonymous'], updated);
      await onRefreshUser();
      message.success('已恢复默认头像');
    },
    onError: (err) => {
      if (err instanceof ApiError && err.status === 409) {
        setAvatarConflict(true);
      }
      setAvatarError(formatApiErrorDescription(err, '移除头像失败'));
    },
  });

  const handleSelectFile = (event: React.ChangeEvent<HTMLInputElement>) => {
    const file = event.target.files?.[0];
    event.target.value = '';
    if (!file) return;

    if (!ALLOWED_AVATAR_TYPES.has(file.type)) {
      setAvatarError('头像仅支持 PNG、JPG、JPEG 图片格式');
      return;
    }
    if (file.size > MAX_AVATAR_BYTES) {
      setAvatarError('头像文件超过 2MB 上限');
      return;
    }

    setAvatarError(null);
    const seq = ++uploadSeqRef.current;
    uploadAvatarMutation.mutate({ file, seq });
  };

  const handleCancelPendingAvatar = () => {
    uploadSeqRef.current += 1;
    setPendingFileId(null);
    setAvatarError(null);
    setAvatarConflict(false);
    setPendingPreviewUrl(null);
  };

  return (
    <ProCard title="个人头像">
      {isLoading ? (
        <Skeleton active avatar paragraph={{ rows: 2 }} />
      ) : (
        <Space orientation="vertical" size={16} style={{ width: '100%' }}>
          <Space size={16} align="center">
            <Avatar
              size={76}
              src={pendingPreviewUrl ?? profile?.avatarUrl ?? undefined}
              alt="当前头像"
            >
              {userInitial}
            </Avatar>
            <div>
              <Typography.Paragraph style={{ marginBottom: 4 }}>
                支持 PNG / JPG / JPEG，单文件不超过 2MB。
              </Typography.Paragraph>
              <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                {profile?.fileStorageEnabled === false
                  ? '当前环境未启用文件服务，自动使用姓名首字展示'
                  : pendingFileId
                    ? '新头像已暂存，保存后立即生效，取消将保留原头像'
                    : '更换头像后旧文件将在保留期结束后自动清理'}
              </Typography.Text>
            </div>
          </Space>

          {avatarError && (
            <Alert
              type="error"
              showIcon
              title={avatarError}
              action={
                avatarConflict ? (
                  <Button
                    size="small"
                    onClick={() => {
                      setAvatarConflict(false);
                      setAvatarError(null);
                      void onRefetchProfile();
                    }}
                  >
                    重新加载
                  </Button>
                ) : undefined
              }
            />
          )}

          <input
            ref={fileInputRef}
            type="file"
            accept="image/png,image/jpeg"
            aria-label="上传头像图片"
            style={{ display: 'none' }}
            onChange={handleSelectFile}
          />

          <Space wrap>
            <Button
              icon={<UploadOutlined />}
              disabled={profile?.fileStorageEnabled === false}
              loading={uploadAvatarMutation.isPending}
              onClick={() => fileInputRef.current?.click()}
            >
              选择图片
            </Button>
            {pendingFileId && (
              <>
                <Button
                  type="primary"
                  icon={<CheckOutlined />}
                  loading={saveAvatarMutation.isPending}
                  onClick={() => saveAvatarMutation.mutate()}
                >
                  保存头像
                </Button>
                <Button
                  icon={<CloseOutlined />}
                  disabled={saveAvatarMutation.isPending}
                  onClick={handleCancelPendingAvatar}
                >
                  取消
                </Button>
              </>
            )}
            {profile?.avatarFileId && !pendingFileId && (
              <Button
                danger
                icon={<DeleteOutlined />}
                loading={deleteAvatarMutation.isPending}
                onClick={() => deleteAvatarMutation.mutate(profile.avatarRowVersion)}
              >
                恢复首字头像
              </Button>
            )}
          </Space>
        </Space>
      )}
    </ProCard>
  );
};
