import React, { useMemo, useState } from 'react';
import {
  Alert,
  App as AntdApp,
  Button,
  Card,
  Empty,
  Form,
  Input,
  InputNumber,
  Modal,
  Popconfirm,
  Select,
  Space,
  Tag,
  Tree,
  Typography,
} from 'antd';
import type { DataNode } from 'antd/es/tree';
import {
  ApartmentOutlined,
  EditOutlined,
  PlusOutlined,
  ReloadOutlined,
  StopOutlined,
  CheckCircleOutlined,
} from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { organizationApi } from '@/api/endpoints';
import type { DepartmentNode } from '@/api/types';

function flattenDepartments(nodes: DepartmentNode[], prefix = ''): { label: string; value: string; node: DepartmentNode }[] {
  const result: { label: string; value: string; node: DepartmentNode }[] = [];
  for (const n of nodes) {
    result.push({ label: `${prefix}${n.name} (${n.code})`, value: n.id, node: n });
    if (n.children?.length) {
      result.push(...flattenDepartments(n.children, `${prefix}　`));
    }
  }
  return result;
}

export const DepartmentsPage: React.FC = () => {
  const { message } = AntdApp.useApp();
  const qc = useQueryClient();
  const [modalOpen, setModalOpen] = useState(false);
  const [editing, setEditing] = useState<DepartmentNode | null>(null);
  const [form] = Form.useForm<{
    name: string;
    code: string;
    parentId?: string | null;
    sortOrder: number;
  }>();

  const { data: tree = [], isLoading, isError, error, refetch } = useQuery({
    queryKey: ['departments', 'tree'],
    queryFn: ({ signal }) => organizationApi.getDepartmentTree(signal),
  });

  const flatOptions = useMemo(() => flattenDepartments(tree), [tree]);

  const saveMutation = useMutation({
    mutationFn: async (values: { name: string; code: string; parentId?: string | null; sortOrder: number }) => {
      if (editing) {
        return organizationApi.updateDepartment(editing.id, {
          name: values.name.trim(),
          parentId: values.parentId ?? null,
          sortOrder: values.sortOrder,
        });
      }
      return organizationApi.createDepartment({
        name: values.name.trim(),
        code: values.code.trim(),
        parentId: values.parentId ?? null,
        sortOrder: values.sortOrder,
      });
    },
    onSuccess: async () => {
      message.success(editing ? '部门已更新' : '部门已创建');
      setModalOpen(false);
      setEditing(null);
      form.resetFields();
      await qc.invalidateQueries({ queryKey: ['departments'] });
    },
  });

  const toggleActiveMutation = useMutation({
    mutationFn: (dept: DepartmentNode) =>
      organizationApi.updateDepartment(dept.id, { isActive: !dept.isActive }),
    onSuccess: async (_, dept) => {
      message.success(dept.isActive ? '部门已停用' : '部门已启用');
      await qc.invalidateQueries({ queryKey: ['departments'] });
    },
  });

  const openCreate = (parentId?: string) => {
    setEditing(null);
    form.setFieldsValue({
      name: '',
      code: '',
      parentId: parentId ?? null,
      sortOrder: 0,
    });
    setModalOpen(true);
  };

  const openEdit = (dept: DepartmentNode) => {
    setEditing(dept);
    form.setFieldsValue({
      name: dept.name,
      code: dept.code,
      parentId: dept.parentId ?? null,
      sortOrder: dept.sortOrder,
    });
    setModalOpen(true);
  };

  const toTreeData = (nodes: DepartmentNode[]): DataNode[] =>
    nodes.map((node) => ({
      key: node.id,
      title: (
        <Space size="middle" wrap>
          <ApartmentOutlined />
          <Typography.Text strong>{node.name}</Typography.Text>
          <Typography.Text type="secondary">({node.code})</Typography.Text>
          <Tag color={node.isActive ? 'success' : 'default'}>
            {node.isActive ? '启用' : '已停用'}
          </Tag>
          <Space size="small">
            <Button
              type="link"
              size="small"
              icon={<PlusOutlined />}
              onClick={(e) => {
                e.stopPropagation();
                openCreate(node.id);
              }}
            >
              加子部门
            </Button>
            <Button
              type="link"
              size="small"
              icon={<EditOutlined />}
              onClick={(e) => {
                e.stopPropagation();
                openEdit(node);
              }}
            >
              编辑
            </Button>
            <Popconfirm
              title={node.isActive ? '确认停用该部门？' : '确认启用该部门？'}
              description={
                node.isActive
                  ? '存在活跃下属部门或启用用户的部门将被拒绝停用，请先转移人员与下属。'
                  : '启用后可重新分配用户到该部门。'
              }
              onConfirm={() => toggleActiveMutation.mutate(node)}
              okText="确认"
              cancelText="取消"
            >
              <Button
                type="link"
                size="small"
                danger={node.isActive}
                icon={node.isActive ? <StopOutlined /> : <CheckCircleOutlined />}
                onClick={(e) => e.stopPropagation()}
              >
                {node.isActive ? '停用' : '启用'}
              </Button>
            </Popconfirm>
          </Space>
        </Space>
      ),
      children: node.children?.length ? toTreeData(node.children) : [],
    }));

  const handleOk = async () => {
    const values = await form.validateFields();
    saveMutation.mutate(values);
  };

  return (
    <Space direction="vertical" size="middle" style={{ width: '100%' }}>
      <div
        style={{
          display: 'flex',
          justifyContent: 'space-between',
          alignItems: 'center',
          flexWrap: 'wrap',
          gap: 12,
        }}
      >
        <Typography.Title level={4} style={{ margin: 0 }}>
          部门管理
        </Typography.Title>
        <Space>
          <Button icon={<ReloadOutlined />} onClick={() => void refetch()} loading={isLoading}>
            刷新
          </Button>
          <Button type="primary" icon={<PlusOutlined />} onClick={() => openCreate()}>
            新建根部门
          </Button>
        </Space>
      </div>

      {isError && (
        <Alert
          type="error"
          showIcon
          message="部门树加载失败"
          description={error instanceof Error ? error.message : '请稍后重试'}
        />
      )}

      <Card loading={isLoading}>
        {tree.length === 0 ? (
          <Empty description="暂无部门数据" />
        ) : (
          <Tree
            showLine
            defaultExpandAll
            selectable={false}
            treeData={toTreeData(tree)}
          />
        )}
      </Card>

      <Modal
        title={editing ? '编辑部门' : '新建部门'}
        open={modalOpen}
        onOk={handleOk}
        onCancel={() => {
          setModalOpen(false);
          setEditing(null);
        }}
        confirmLoading={saveMutation.isPending}
        okText="保存"
        cancelText="取消"
        destroyOnClose
      >
        <Form form={form} layout="vertical" initialValues={{ sortOrder: 0 }}>
          <Form.Item
            label="部门名称"
            name="name"
            rules={[{ required: true, message: '请输入部门名称' }]}
          >
            <Input placeholder="例如：研发一部" />
          </Form.Item>
          <Form.Item
            label="部门编码"
            name="code"
            rules={[{ required: true, message: '请输入部门编码' }]}
          >
            <Input placeholder="例如：DEPT-RD-1" disabled={Boolean(editing)} />
          </Form.Item>
          <Form.Item label="上级部门" name="parentId">
            <Select
              allowClear
              placeholder="留空则为顶级部门"
              options={flatOptions
                .filter((opt) => opt.value !== editing?.id)
                .map((opt) => ({ label: opt.label, value: opt.value }))}
            />
          </Form.Item>
          <Form.Item label="排序号" name="sortOrder">
            <InputNumber style={{ width: '100%' }} min={0} max={9999} />
          </Form.Item>
        </Form>
      </Modal>
    </Space>
  );
};
