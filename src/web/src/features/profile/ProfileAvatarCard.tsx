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
import { useI18n } from '@/shared/i18n';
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
  const { t } = useI18n();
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
      message.info(t('profile.avatarStagedMsg'));
    },
    onError: (err, { seq }) => {
      if (!mountedRef.current || seq !== uploadSeqRef.current) return;
      setAvatarError(formatApiErrorDescription(err, t('profile.avatarUploadFail')));
    },
  });

  const saveAvatarMutation = useMutation({
    mutationFn: async () => {
      if (!profile || !pendingFileId) {
        throw new Error(t('profile.avatarMissingFile'));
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
      message.success(t('profile.avatarUpdated'));
    },
    onError: (err) => {
      if (err instanceof ApiError && err.status === 409) {
        setAvatarConflict(true);
      }
      setAvatarError(formatApiErrorDescription(err, t('profile.avatarSaveFail')));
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
      message.success(t('profile.avatarDeleted'));
    },
    onError: (err) => {
      if (err instanceof ApiError && err.status === 409) {
        setAvatarConflict(true);
      }
      setAvatarError(formatApiErrorDescription(err, t('profile.avatarDeleteFail')));
    },
  });

  const handleSelectFile = (event: React.ChangeEvent<HTMLInputElement>) => {
    const file = event.target.files?.[0];
    event.target.value = '';
    if (!file) return;

    if (!ALLOWED_AVATAR_TYPES.has(file.type)) {
      setAvatarError(t('profile.avatarInvalidType'));
      return;
    }
    if (file.size > MAX_AVATAR_BYTES) {
      setAvatarError(t('profile.avatarTooLarge'));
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
    <ProCard title={t('profile.avatarTitle')}>
      {isLoading ? (
        <Skeleton active avatar paragraph={{ rows: 2 }} />
      ) : (
        <Space orientation="vertical" size={16} style={{ width: '100%' }}>
          <Space size={16} align="center">
            <Avatar
              size={76}
              src={pendingPreviewUrl ?? profile?.avatarUrl ?? undefined}
              alt={t('profile.avatarAlt')}
            >
              {userInitial}
            </Avatar>
            <div>
              <Typography.Paragraph style={{ marginBottom: 4 }}>
                {t('profile.avatarSpec')}
              </Typography.Paragraph>
              <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                {profile?.fileStorageEnabled === false
                  ? t('profile.avatarDisabledHint')
                  : pendingFileId
                    ? t('profile.avatarPendingHint')
                    : t('profile.avatarReplaceHint')}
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
                    {t('common.reload')}
                  </Button>
                ) : undefined
              }
            />
          )}

          <input
            ref={fileInputRef}
            type="file"
            accept="image/png,image/jpeg"
            aria-label={t('profile.avatarUploadLabel')}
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
              {t('profile.avatarSelectButton')}
            </Button>
            {pendingFileId && (
              <>
                <Button
                  type="primary"
                  icon={<CheckOutlined />}
                  loading={saveAvatarMutation.isPending}
                  onClick={() => saveAvatarMutation.mutate()}
                >
                  {t('profile.avatarSaveButton')}
                </Button>
                <Button
                  icon={<CloseOutlined />}
                  disabled={saveAvatarMutation.isPending}
                  onClick={handleCancelPendingAvatar}
                >
                  {t('common.cancel')}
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
                {t('profile.avatarResetButton')}
              </Button>
            )}
          </Space>
        </Space>
      )}
    </ProCard>
  );
};
