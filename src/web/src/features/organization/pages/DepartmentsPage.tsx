import { useI18n } from '@/shared/i18n';
import { PageContainer } from '@ant-design/pro-components/layout';
import React, { useCallback, useMemo, useState } from 'react';
import {
  App as AntdApp,
  Button,
  Card,
  Empty,
  Popconfirm,
  Space,
  Tag,
  Tree,
  Typography,
} from 'antd';
import type { DataNode } from 'antd/es/tree';
import {
  ApartmentOutlined,
  CheckCircleOutlined,
  EditOutlined,
  PlusOutlined,
  ReloadOutlined,
  StopOutlined,
} from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { organizationApi } from '../api';
import type { DepartmentNode } from '../types';
import { useAuthAccess } from '@/app/providers/AuthContext';
import { BUTTON_CODES } from '../constants/buttonCodes';
import { departmentsKeys } from '../api/queryKeys';
import { DepartmentFormModal } from '../components/DepartmentFormModal';

export const DepartmentsPage: React.FC = () => {
  const { t } = useI18n();
  const { message } = AntdApp.useApp();
  const { hasPermission, hasButton } = useAuthAccess();
  const canManage = hasPermission('departments.manage');
  const canCreate = canManage && hasButton(BUTTON_CODES.DEPARTMENTS_CREATE);
  const canEdit = canManage && hasButton(BUTTON_CODES.DEPARTMENTS_EDIT);
  const canToggle = canManage && hasButton(BUTTON_CODES.DEPARTMENTS_TOGGLE);
  const qc = useQueryClient();
  const [modalOpen, setModalOpen] = useState(false);
  const [editing, setEditing] = useState<DepartmentNode | null>(null);
  const [initialParentId, setInitialParentId] = useState<string | null>(null);

  const { data: tree = [], isLoading, refetch } = useQuery({
    queryKey: departmentsKeys.tree,
    queryFn: ({ signal }) => organizationApi.getDepartmentTree(signal),
  });

  const toggleActiveMutation = useMutation({
    mutationFn: (dept: DepartmentNode) =>
      organizationApi.updateDepartment(dept.id, { isActive: !dept.isActive, rowVersion: dept.rowVersion }),
    onSuccess: async (_, dept) => {
      message.success(dept.isActive ? t('organization.departmentDisabled') : t('organization.departmentEnabled'));
      await qc.invalidateQueries({ queryKey: departmentsKeys.all });
    },
  });

  const toggleDepartmentActive = toggleActiveMutation.mutate;

  const openCreate = useCallback((parentId?: string) => {
    setEditing(null);
    setInitialParentId(parentId ?? null);
    setModalOpen(true);
  }, []);

  const openEdit = useCallback((dept: DepartmentNode) => {
    setEditing(dept);
    setInitialParentId(null);
    setModalOpen(true);
  }, []);

  const treeData = useMemo<DataNode[]>(() => {
    const toTreeData = (nodes: DepartmentNode[]): DataNode[] =>
      nodes.map((node) => ({
        key: node.id,
        title: (
          <Space size="middle" wrap>
            <ApartmentOutlined />
            <Typography.Text strong>{node.name}</Typography.Text>
            <Typography.Text type="secondary">({node.code})</Typography.Text>
            <Tag color={node.isActive ? 'success' : 'default'}>
              {node.isActive ? t('common.enabled') : t('organization.departmentInactive')}
            </Tag>
            {(canCreate || canEdit || canToggle) && (
              <Space size="small">
                {canCreate && (
                  <Button
                    type="link"
                    size="small"
                    icon={<PlusOutlined />}
                    disabled={!node.isActive}
                    onClick={(e) => {
                      e.stopPropagation();
                      openCreate(node.id);
                    }}
                  >
                    {t('organization.departmentAddChild')}
                  </Button>
                )}
                {canEdit && (
                  <Button
                    type="link"
                    size="small"
                    icon={<EditOutlined />}
                    onClick={(e) => {
                      e.stopPropagation();
                      openEdit(node);
                    }}
                  >
                    {t('common.edit')}
                  </Button>
                )}
                {canToggle && (
                  <Popconfirm
                    title={node.isActive ? t('organization.departmentDisableConfirm') : t('organization.departmentEnableConfirm')}
                    description={
                      node.isActive
                        ? t('organization.departmentDisableDesc')
                        : t('organization.departmentEnableDesc')
                    }
                    onConfirm={() => toggleDepartmentActive(node)}
                    okText={t('common.confirm')}
                    cancelText={t('common.cancel')}
                  >
                    <Button
                      type="link"
                      size="small"
                      danger={node.isActive}
                      icon={node.isActive ? <StopOutlined /> : <CheckCircleOutlined />}
                      onClick={(e) => e.stopPropagation()}
                    >
                      {node.isActive ? t('common.disable') : t('common.enable')}
                    </Button>
                  </Popconfirm>
                )}
              </Space>
            )}
          </Space>
        ),
        children: node.children?.length ? toTreeData(node.children) : [],
      }));

    return toTreeData(tree);
  }, [canCreate, canEdit, canToggle, openCreate, openEdit, toggleDepartmentActive, tree, t]);

  return (
    <PageContainer
      title={<h1>{t('organization.departmentsTitle')}</h1>}
      extra={
        <Space wrap>
          <Button icon={<ReloadOutlined />} onClick={() => void refetch()} loading={isLoading}>
            {t('common.refresh')}
          </Button>
          {canCreate && (
            <Button type="primary" icon={<PlusOutlined />} onClick={() => openCreate()}>
              {t('organization.departmentCreateRoot')}
            </Button>
          )}
        </Space>
      }
    >
      <div className="page-stack">
        <Card loading={isLoading}>
          {tree.length === 0 ? (
            <Empty description={t('organization.departmentEmpty')} />
          ) : (
            <Tree showLine defaultExpandAll selectable={false} treeData={treeData} />
          )}
        </Card>

        {modalOpen && (
          <DepartmentFormModal
            key={editing?.id ?? `new:${initialParentId ?? 'root'}`}
            editing={editing}
            initialParentId={initialParentId}
            tree={tree}
            onClose={() => {
              setModalOpen(false);
              setEditing(null);
            }}
          />
        )}
      </div>
    </PageContainer>
  );
};
