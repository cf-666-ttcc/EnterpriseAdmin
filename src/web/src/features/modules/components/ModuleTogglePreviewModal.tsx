import React, { useState } from 'react';
import {
  Alert,
  App as AntdApp,
  Button,
  Descriptions,
  Empty,
  Form,
  Input,
  Modal,
  Skeleton,
  Space,
  Tag,
  Typography,
} from 'antd';
import { useMutation, useQuery } from '@tanstack/react-query';
import { ApiError } from '@/api/client';
import { hasTranslation, useI18n } from '@/shared/i18n';
import { modulesApi } from '../api';
import { modulesKeys } from '../api/queryKeys';
import type { ModuleDesiredStatus, ModuleStatusDto } from '../types';

export interface PendingModuleToggleTarget {
  module: ModuleStatusDto;
  targetState: ModuleDesiredStatus;
}

export interface ModuleTogglePreviewModalProps {
  target: PendingModuleToggleTarget;
  moduleName: (key: string, name: string) => string;
  diagnostic: (text: string) => string;
  onClose: () => void;
  onChanged: () => Promise<void>;
}

export const ModuleTogglePreviewModal: React.FC<ModuleTogglePreviewModalProps> = ({
  target,
  moduleName,
  diagnostic,
  onClose,
  onChanged,
}) => {
  const { message } = AntdApp.useApp();
  const { t } = useI18n();
  const [reasonForm] = Form.useForm<{ reason: string }>();
  const [conflictDetected, setConflictDetected] = useState(false);

  const previewQuery = useQuery({
    queryKey: [...modulesKeys.all, 'preview', target.module.key, target.targetState] as const,
    queryFn: () => modulesApi.preview(target.module.key, { targetState: target.targetState }),
    gcTime: 0,
    retry: false,
  });

  const preview = previewQuery.data;

  const executeMutation = useMutation({
    mutationFn: async (reason: string) => {
      if (!preview) throw new Error('Missing preview');
      return modulesApi.updateState(target.module.key, {
        targetState: target.targetState,
        rowVersion: preview.rowVersion,
        reason: reason.trim(),
      });
    },
    onSuccess: async (updated) => {
      const label = moduleName(updated.key, updated.name || target.module.name || updated.key);
      if (updated.status === 'Draining') {
        message.info(t('modules.msgDraining', { name: label }));
      } else if (updated.status === 'PendingRestart') {
        message.warning(t('modules.msgPendingRestart', { name: label }));
      } else if (updated.status === 'Disabled') {
        message.success(t('modules.msgDisabled', { name: label }));
      } else {
        message.success(t('modules.msgEnabled', { name: label }));
      }
      onClose();
      await onChanged();
    },
    onError: (err) => {
      if (err instanceof ApiError && err.status === 409) {
        setConflictDetected(true);
      }
    },
  });

  const handleRepreview = () => {
    setConflictDetected(false);
    void previewQuery.refetch();
  };

  const renderSurfaceTags = (items: readonly string[]) =>
    items.length > 0 ? (
      <Space size={[4, 4]} wrap>
        {items.map((item) => (
          <Tag key={item}>{item}</Tag>
        ))}
      </Space>
    ) : (
      <Typography.Text type="secondary">{t('common.none')}</Typography.Text>
    );

  return (
    <Modal
      open
      width={680}
      title={t(
        target.targetState === 'Enabled'
          ? 'modules.previewTitleEnable'
          : 'modules.previewTitleDisable',
        { name: moduleName(target.module.key, target.module.name) },
      )}
      onCancel={() => {
        if (!executeMutation.isPending) onClose();
      }}
      okText={
        target.targetState === 'Enabled'
          ? t('modules.confirmEnable')
          : t('modules.confirmDisable')
      }
      cancelText={t('common.cancel')}
      okButtonProps={{
        danger: target.targetState === 'Disabled',
        disabled:
          previewQuery.isFetching ||
          !preview ||
          !preview.canExecute ||
          conflictDetected,
        loading: executeMutation.isPending,
        'data-testid': 'module-preview-confirm-btn',
      } as React.ComponentProps<typeof Button>}
      onOk={() => reasonForm.submit()}
    >
      <div data-testid="module-preview-modal">
        {previewQuery.isLoading || previewQuery.isFetching ? (
          <Skeleton active paragraph={{ rows: 5 }} />
        ) : previewQuery.isError ? (
          <Empty
            image={Empty.PRESENTED_IMAGE_SIMPLE}
            description={t('modules.previewFailed')}
          >
            <Button size="small" onClick={handleRepreview}>
              {t('common.retry')}
            </Button>
          </Empty>
        ) : preview ? (
          <Space orientation="vertical" size={14} style={{ width: '100%' }}>
            {conflictDetected && (
              <Alert
                type="warning"
                showIcon
                title={t('modules.conflictTitle')}
                description={t('modules.conflictDesc')}
                action={
                  <Button
                    size="small"
                    data-testid="module-repreview-btn"
                    onClick={handleRepreview}
                  >
                    {t('modules.repreview')}
                  </Button>
                }
              />
            )}

            {preview.blockers.length > 0 && (
              <Alert
                type="error"
                showIcon
                data-testid="module-preview-blockers"
                title={t('modules.previewBlockersTitle')}
                description={
                  <ul style={{ margin: 0, paddingLeft: 18 }}>
                    {preview.blockers.map((blocker, idx) => {
                      const [code, dependency] = blocker.split(':');
                      const key = `modules.blocker.${code}`;
                      if (dependency && hasTranslation(key)) {
                        const name = moduleName(dependency, dependency);
                        return (
                          <li key={idx}>
                            {t(key, {
                              module: name === dependency ? name : `${name} (${dependency})`,
                            })}
                          </li>
                        );
                      }
                      return (
                        <li key={idx}>
                          {hasTranslation(`errors.${blocker}`)
                            ? t(`errors.${blocker}`)
                            : diagnostic(blocker)}
                        </li>
                      );
                    })}
                  </ul>
                }
              />
            )}

            {(preview.warnings.length > 0 ||
              preview.willDrain ||
              preview.willRequireRestart ||
              (target.targetState === 'Disabled' && preview.activeScheduleCount > 0) ||
              target.targetState === 'Enabled') && (
              <Alert
                type="warning"
                showIcon
                data-testid="module-preview-warnings"
                title={t('modules.previewWarningsTitle')}
                description={
                  <ul style={{ margin: 0, paddingLeft: 18 }}>
                    {preview.willDrain && (
                      <li>
                        {t('modules.previewWillDrain', { count: preview.inFlightJobCount })}
                      </li>
                    )}
                    {target.targetState === 'Disabled' && preview.activeScheduleCount > 0 && (
                      <li>
                        {t('modules.previewActiveSchedules', {
                          count: preview.activeScheduleCount,
                        })}
                      </li>
                    )}
                    {preview.willRequireRestart && (
                      <li>{t('modules.previewWillRequireRestart')}</li>
                    )}
                    {target.targetState === 'Enabled' && (
                      <li>{t('modules.previewReenableNote')}</li>
                    )}
                    {preview.warnings.map((w, idx) => (
                      <li key={`warn-${idx}`}>{w}</li>
                    ))}
                  </ul>
                }
              />
            )}

            <Descriptions size="small" bordered column={1}>
              <Descriptions.Item label={t('modules.surfaceMenus')}>
                {renderSurfaceTags(preview.affectedMenus)}
              </Descriptions.Item>
              <Descriptions.Item label={t('modules.surfacePermissions')}>
                {renderSurfaceTags(preview.affectedPermissions)}
              </Descriptions.Item>
              <Descriptions.Item label={t('modules.surfaceJobTypes')}>
                {renderSurfaceTags(preview.affectedJobTypes)}
              </Descriptions.Item>
              <Descriptions.Item label={t('modules.surfaceCards')}>
                {renderSurfaceTags(preview.affectedCards)}
              </Descriptions.Item>
              <Descriptions.Item label={t('modules.surfaceAgentTools')}>
                {renderSurfaceTags(preview.affectedAgentTools ?? [])}
              </Descriptions.Item>
              <Descriptions.Item label={t('modules.surfaceAgents')}>
                {renderSurfaceTags(preview.affectedAgents ?? [])}
              </Descriptions.Item>
            </Descriptions>

            {preview.canExecute && (
              <Form<{ reason: string }>
                form={reasonForm}
                layout="vertical"
                onFinish={({ reason }) => {
                  setConflictDetected(false);
                  executeMutation.mutate(reason);
                }}
              >
                <Form.Item
                  name="reason"
                  label={t('common.reason')}
                  rules={[
                    { required: true, whitespace: true, message: t('common.reasonRequired') },
                  ]}
                >
                  <Input.TextArea
                    rows={3}
                    maxLength={500}
                    placeholder={t('common.reasonPlaceholder')}
                    data-testid="module-reason-input"
                  />
                </Form.Item>
              </Form>
            )}
          </Space>
        ) : null}
      </div>
    </Modal>
  );
};
