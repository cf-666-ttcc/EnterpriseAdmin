import React from 'react';
import { Alert, App as AntdApp, Button, Drawer, Skeleton, Space } from 'antd';
import { formatApiErrorDescription } from '@/shared/formErrors';
import { useDirtyGuard } from '@/shared/hooks/useDirtyGuard';
import { useI18n } from '@/shared/i18n';

export interface EditDrawerProps {
  open: boolean;
  title: string;
  width?: number;
  loading?: boolean;
  loadError?: unknown;
  onRetryLoad?: () => void;
  submitting?: boolean;
  isDirty?: boolean;
  errorMessage?: string | null;
  conflictMessage?: string | null;
  onReloadConflict?: () => void;
  onClose: () => void;
  onSubmit: () => void;
  submitText?: string;
  children: React.ReactNode;
}

export const EditDrawer: React.FC<EditDrawerProps> = ({
  open,
  title,
  width = 520,
  loading = false,
  loadError,
  onRetryLoad,
  submitting = false,
  isDirty = false,
  errorMessage,
  conflictMessage,
  onReloadConflict,
  onClose,
  onSubmit,
  submitText,
  children,
}) => {
  const { modal } = AntdApp.useApp();
  const { t } = useI18n();
  useDirtyGuard(open && isDirty);

  const handleRequestClose = () => {
    if (submitting) return;
    if (isDirty) {
      modal.confirm({
        title: t('common.drawerDiscardTitle'),
        content: t('common.drawerDiscardContent'),
        okText: t('common.drawerDiscardOk'),
        okType: 'danger',
        cancelText: t('common.drawerDiscardCancel'),
        onOk: onClose,
      });
      return;
    }
    onClose();
  };

  return (
    <Drawer
      open={open}
      title={title}
      size={width}
      destroyOnHidden
      mask={{ closable: !isDirty }}
      onClose={handleRequestClose}
      footer={
        <div style={{ display: 'flex', justifyContent: 'flex-end' }}>
          <Space>
            <Button onClick={handleRequestClose} disabled={submitting}>
              {t('common.cancel')}
            </Button>
            <Button
              type="primary"
              loading={submitting}
              disabled={loading || Boolean(loadError)}
              onClick={onSubmit}
            >
              {submitText ?? t('common.save')}
            </Button>
          </Space>
        </div>
      }
    >
      {conflictMessage && (
        <Alert
          type="warning"
          showIcon
          style={{ marginBottom: 16 }}
          title={t('common.drawerConflictTitle')}
          description={conflictMessage}
          action={
            onReloadConflict && (
              <Button size="small" onClick={onReloadConflict}>
                {t('common.reload')}
              </Button>
            )
          }
        />
      )}
      {errorMessage && !conflictMessage && !loadError && (
        <Alert type="error" showIcon style={{ marginBottom: 16 }} title={errorMessage} />
      )}
      {loadError ? (
        <Alert
          type="error"
          showIcon
          title={t('common.drawerDetailLoadError')}
          description={formatApiErrorDescription(loadError, t('common.drawerDetailLoadErrorDesc'))}
          action={
            onRetryLoad && (
              <Button size="small" onClick={onRetryLoad}>
                {t('common.retry')}
              </Button>
            )
          }
        />
      ) : loading ? (
        <Skeleton active paragraph={{ rows: 5 }} />
      ) : (
        children
      )}
    </Drawer>
  );
};

export interface DetailDrawerProps {
  open: boolean;
  title: string;
  width?: number;
  loading?: boolean;
  error?: unknown;
  onRetry?: () => void;
  onClose: () => void;
  extra?: React.ReactNode;
  children: React.ReactNode;
}

export const DetailDrawer: React.FC<DetailDrawerProps> = ({
  open,
  title,
  width = 640,
  loading = false,
  error,
  onRetry,
  onClose,
  extra,
  children,
}) => {
  const { t } = useI18n();
  return (
    <Drawer
      open={open}
      title={title}
      size={width}
      destroyOnHidden
      onClose={onClose}
      extra={extra}
    >
      {error ? (
        <Alert
          type="error"
          showIcon
          title={t('common.drawerDetailLoadError')}
          description={formatApiErrorDescription(error)}
          action={
            onRetry && (
              <Button size="small" onClick={onRetry}>
                {t('common.retry')}
              </Button>
            )
          }
        />
      ) : loading ? (
        <Skeleton active paragraph={{ rows: 6 }} />
      ) : (
        children
      )}
    </Drawer>
  );
};
