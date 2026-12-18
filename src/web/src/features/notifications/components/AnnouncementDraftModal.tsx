import { useMemo, useState } from 'react';
import {
  Alert,
  Button,
  Checkbox,
  Form,
  Input,
  Modal,
  Space,
  Tag,
  Typography,
  Upload,
} from 'antd';
import { PaperClipOutlined } from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { filesApi } from '@/features/files/api';
import { filesKeys } from '@/features/files/api/queryKeys';
import { DepartmentTreeSelect, RoleSelect, UserSelect } from '@/shared/components/OrgSelectors';
import { useDirtyGuard } from '@/shared/hooks/useDirtyGuard';
import { useI18n } from '@/shared/i18n';
import { applyApiFormError } from '@/shared/utils/formErrors';
import { announcementsApi } from '../api';
import { announcementsKeys } from '../api/queryKeys';
import type { AnnouncementForm, AnnouncementView } from '../types';

export interface AnnouncementDraftModalProps {
  editing: AnnouncementView | null;
  filesEnabled: boolean;
  onClose: () => void;
  onSaved: (isNew: boolean) => void;
}

const VALID_DRAFT_FIELDS = new Set(['title', 'summary', 'body', 'departments', 'users', 'roles']);

/**
 * Isolated draft modal mounted per edit/create session so Form mounts with
 * `initialValues` directly rather than racing Modal's `destroyOnHidden`.
 */
export function AnnouncementDraftModal({
  editing,
  filesEnabled,
  onClose,
  onSaved,
}: AnnouncementDraftModalProps) {
  const { t } = useI18n();
  const qc = useQueryClient();
  const [form] = Form.useForm<AnnouncementForm>();
  const all = Form.useWatch('all', form);

  const [isDraftDirty, setIsDraftDirty] = useState(false);
  const [files, setFiles] = useState<{ id: string; name: string }[]>(() =>
    editing?.files.map((id, i) => ({
      id,
      name: t('notifications.attachmentDefaultName', { index: i + 1 }),
    })) ?? [],
  );

  useDirtyGuard(isDraftDirty);

  const initialValues = useMemo<AnnouncementForm | undefined>(
    () =>
      editing
        ? {
            title: editing.title,
            body: editing.body,
            summary: editing.summary,
            requireAcknowledgement: editing.requireAcknowledgement,
            ...editing.audience,
          }
        : undefined,
    [editing],
  );

  const storage = useQuery({
    queryKey: filesKeys.purposes,
    queryFn: ({ signal }) => filesApi.getPurposes(signal),
    enabled: filesEnabled,
    retry: false,
  });

  const upload = useMutation({
    mutationFn: (file: File) => filesApi.upload(file, 'announcement'),
    onSuccess: (result, file) => {
      setIsDraftDirty(true);
      setFiles((current) => [...current, { id: result.id, name: file.name }]);
    },
  });

  const save = useMutation({
    mutationFn: ({ all: allFlag, departments, roles, users, ...fields }: AnnouncementForm) =>
      announcementsApi.save(editing?.id, {
        ...fields,
        requireAcknowledgement: !!fields.requireAcknowledgement,
        version: editing?.version,
        files: files.map((f) => f.id),
        audience: {
          all: !!allFlag,
          departments: allFlag ? [] : (departments ?? []),
          roles: allFlag ? [] : (roles ?? []),
          users: allFlag ? [] : (users ?? []),
        },
      }),
    onSuccess: () => {
      setIsDraftDirty(false);
      onSaved(!editing);
      return qc.invalidateQueries({ queryKey: announcementsKeys.all });
    },
    onError: (err) => {
      applyApiFormError(form, err, {
        validFields: VALID_DRAFT_FIELDS,
        fallbackMessage: t('notifications.saveDraftFailed'),
      });
    },
  });

  return (
    <Modal
      title={editing ? t('notifications.editDraft') : t('notifications.newAnnouncement')}
      open
      width={650}
      closable={!upload.isPending && !save.isPending}
      cancelButtonProps={{ disabled: upload.isPending || save.isPending }}
      onCancel={() => {
        if (!upload.isPending && !save.isPending) {
          setIsDraftDirty(false);
          onClose();
        }
      }}
      onOk={() => form.submit()}
      okText={t('notifications.saveDraft')}
      cancelText={t('common.cancel')}
      confirmLoading={save.isPending}
      okButtonProps={{ disabled: upload.isPending }}
    >
      <Form
        layout="vertical"
        form={form}
        initialValues={initialValues}
        onValuesChange={() => setIsDraftDirty(true)}
        onFinish={(values) => save.mutate(values)}
      >
        <Form.Item name="title" label={t('notifications.fieldTitle')} rules={[{ required: true }]}>
          <Input maxLength={180} />
        </Form.Item>
        <Form.Item name="summary" label={t('notifications.fieldSummary')}>
          <Input maxLength={500} />
        </Form.Item>
        <Form.Item name="body" label={t('notifications.fieldBody')} rules={[{ required: true }]}>
          <Input.TextArea rows={4} maxLength={20000} />
        </Form.Item>
        <Space>
          <Form.Item name="requireAcknowledgement" valuePropName="checked">
            <Checkbox>{t('notifications.fieldRequireAck')}</Checkbox>
          </Form.Item>
          <Form.Item name="all" valuePropName="checked">
            <Checkbox>{t('notifications.fieldAllUsers')}</Checkbox>
          </Form.Item>
        </Space>
        {!all && (
          <>
            <Form.Item name="departments" label={t('notifications.fieldDepartments')}>
              <DepartmentTreeSelect multiple disableInactive />
            </Form.Item>
            <Form.Item name="roles" label={t('notifications.fieldRoles')}>
              <RoleSelect />
            </Form.Item>
            <Form.Item name="users" label={t('notifications.fieldUsers')}>
              <UserSelect mode="multiple" />
            </Form.Item>
          </>
        )}
        {!filesEnabled ? (
          <Typography.Text type="secondary">
            {t('notifications.storageUnavailable')}
          </Typography.Text>
        ) : storage.error ? (
          <Alert type="warning" showIcon title={t('notifications.storageUnavailable')} />
        ) : storage.isLoading ? (
          <span>{t('notifications.loadingStorage')}</span>
        ) : storage.data?.fileStorageEnabled ? (
          <Upload
            showUploadList={false}
            disabled={upload.isPending || files.length >= 10}
            beforeUpload={(file) => {
              upload.mutate(file);
              return false;
            }}
          >
            <Button icon={<PaperClipOutlined />} loading={upload.isPending}>
              {t('notifications.addAttachment')}
            </Button>
          </Upload>
        ) : (
          <span>{t('notifications.storageUnavailable')}</span>
        )}
        <div style={{ marginTop: 8 }}>
          {files.map((file) => (
            <Tag
              key={file.id}
              closable
              onClose={() => {
                setIsDraftDirty(true);
                setFiles(files.filter((f) => f.id !== file.id));
              }}
            >
              {file.name}
            </Tag>
          ))}
        </div>
      </Form>
    </Modal>
  );
}
