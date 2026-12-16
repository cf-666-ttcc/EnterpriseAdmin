import React from 'react';
import { Alert, App as AntdApp, Button, Drawer, Skeleton, Space } from 'antd';
import { formatApiErrorDescription } from '@/shared/formErrors';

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
  submitText = '保存',
  children,
}) => {
  const { modal } = AntdApp.useApp();

  const handleRequestClose = () => {
    if (submitting) return;
    if (isDirty) {
      modal.confirm({
        title: '放弃未保存的修改？',
        content: '当前表单存在尚未保存的更改，关闭后这些内容将丢失。',
        okText: '放弃修改',
        okType: 'danger',
        cancelText: '继续编辑',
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
              取消
            </Button>
            <Button
              type="primary"
              loading={submitting}
              disabled={loading || Boolean(loadError)}
              onClick={onSubmit}
            >
              {submitText}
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
          title="数据版本已变更"
          description={conflictMessage}
          action={
            onReloadConflict && (
              <Button size="small" onClick={onReloadConflict}>
                重新加载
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
          title="详情加载失败"
          description={formatApiErrorDescription(loadError, '无法获取最新记录详情，请重试')}
          action={
            onRetryLoad && (
              <Button size="small" onClick={onRetryLoad}>
                重试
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
}) => (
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
        title="详情加载失败"
        description={formatApiErrorDescription(error)}
        action={
          onRetry && (
            <Button size="small" onClick={onRetry}>
              重试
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
