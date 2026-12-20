import { PageContainer } from '@ant-design/pro-components/layout';
import { ProList } from '@ant-design/pro-components/list';
import { ProTable, type ProColumns } from '@ant-design/pro-components/table';
import React, { useMemo, useState } from 'react';
import {
  Button,
  Col,
  Empty,
  Row,
  Space,
  Tag,
} from 'antd';
import { EditOutlined, PlusOutlined, ReloadOutlined } from '@ant-design/icons';
import { useQuery } from '@tanstack/react-query';
import { useAuthAccess } from '@/app/providers/AuthContext';
import { useResizableColumns } from '@/shared/hooks/useResizableColumns';
import { useI18n } from '@/shared/i18n';
import { systemApi } from '../api';
import { DictionaryItemModal } from '../components/DictionaryItemModal';
import { DictionaryTypeModal } from '../components/DictionaryTypeModal';
import { BUTTON_CODES } from '../constants/buttonCodes';
import { dictionariesKeys } from '../api/queryKeys';
import type { DictionaryItemDto, DictionaryTypeDto } from '../types';

export const DictionariesPage: React.FC = () => {
  const { t } = useI18n();
  const { hasPermission, hasButton } = useAuthAccess();
  const canManage =
    hasPermission('dictionaries.manage') && hasButton(BUTTON_CODES.DICTIONARIES_MANAGE);

  const [selectedCode, setSelectedCode] = useState<string | null>(null);
  const [typeModalOpen, setTypeModalOpen] = useState(false);
  const [itemModalOpen, setItemModalOpen] = useState(false);
  const [editingItem, setEditingItem] = useState<DictionaryItemDto | null>(null);

  const query = useQuery({
    queryKey: dictionariesKeys.all,
    queryFn: ({ signal }) => systemApi.listDictionaries(signal),
  });

  const types = query.data ?? [];
  const activeType: DictionaryTypeDto | undefined =
    types.find((type) => type.code === selectedCode) ?? types[0];

  const handleReloadItemConflict = async () => {
    const result = await query.refetch();
    if (!activeType || !editingItem) return;
    const latestType = result.data?.find((d) => d.code === activeType.code);
    const latestItem = latestType?.items.find((i) => i.id === editingItem.id) ?? null;
    if (latestItem) {
      setEditingItem(latestItem);
    }
  };

  const itemColumns = useMemo<ProColumns<DictionaryItemDto>[]>(
    () => [
      { title: t('system.dictColCode'), dataIndex: 'value', key: 'value', width: 150 },
      { title: t('system.dictColLabel'), dataIndex: 'label', key: 'label' },
      { title: t('common.sortOrder'), dataIndex: 'sortOrder', key: 'sortOrder', width: 90 },
      {
        title: t('common.status'),
        dataIndex: 'isActive',
        key: 'isActive',
        width: 100,
        render: (_, { isActive: active }) => (
          <Tag color={active ? 'success' : 'default'}>
            {active ? t('system.dictStatusActive') : t('system.dictStatusInactive')}
          </Tag>
        ),
      },
      ...(canManage
        ? [
            {
              title: t('common.actions'),
              key: 'actions',
              width: 100,
              render: (_: unknown, record: DictionaryItemDto) => (
                <Button
                  type="link"
                  size="small"
                  icon={<EditOutlined />}
                  data-testid={`dict-edit-item-${record.value}`}
                  onClick={() => {
                    setEditingItem(record);
                    setItemModalOpen(true);
                  }}
                >
                  {t('common.edit')}
                </Button>
              ),
            },
          ]
        : []),
    ],
    [canManage, t],
  );

  const { columns: resizableItemColumns, components: itemTableComponents } = useResizableColumns(
    itemColumns,
    { tableKey: 'system.dictionaries' },
  );

  const activeTypeCode = activeType?.code;
  const typeListColumns = useMemo(
    () => [
      {
        listSlot: 'title' as const,
        dataIndex: 'name',
        render: (_: unknown, type: DictionaryTypeDto) => (
          <button
            className="list-title-button"
            type="button"
            aria-pressed={activeTypeCode === type.code}
          >
            {type.name}
          </button>
        ),
      },
      { listSlot: 'description' as const, dataIndex: 'code' },
      {
        listSlot: 'aside' as const,
        key: 'count',
        render: (_: unknown, type: DictionaryTypeDto) => (
          <Tag>{t('system.dictItemsCount', { count: type.items.length })}</Tag>
        ),
      },
    ],
    [activeTypeCode, t],
  );

  return (
    <PageContainer
      title={<h1>{t('system.dictTitle')}</h1>}
      content={t('system.dictSubtitle')}
      extra={
        <Space wrap>
          <Button
            icon={<ReloadOutlined />}
            onClick={() => void query.refetch()}
            loading={query.isFetching}
          >
            {t('common.refresh')}
          </Button>
          {canManage && (
            <Button
              type="primary"
              icon={<PlusOutlined />}
              onClick={() => setTypeModalOpen(true)}
            >
              {t('system.dictCreateType')}
            </Button>
          )}
        </Space>
      }
    >
      <div className="page-stack" data-testid="dictionaries-page">
        <Row gutter={[16, 16]}>
          <Col xs={24} md={8}>
            <ProList<DictionaryTypeDto>
              headerTitle={t('system.dictTypesHeader')}
              className="compact-list"
              rowKey="code"
              loading={query.isLoading}
              dataSource={types}
              locale={{ emptyText: <Empty description={t('system.dictTypesEmpty')} /> }}
              onItem={(type) => ({
                onClick: () => setSelectedCode(type.code),
                className: activeType?.code === type.code ? 'list-item-highlight' : undefined,
              })}
              columns={typeListColumns}
            />
          </Col>

          <Col xs={24} md={16}>
            <ProTable<DictionaryItemDto>
              headerTitle={
                activeType
                  ? t('system.dictItemsHeaderNamed', {
                      name: activeType.name,
                      code: activeType.code,
                    })
                  : t('system.dictItemsHeader')
              }
              scroll={{ x: 580 }}
              toolBarRender={() =>
                activeType && canManage
                  ? [
                      <Button
                        key="create"
                        type="primary"
                        size="small"
                        icon={<PlusOutlined />}
                        onClick={() => {
                          setEditingItem(null);
                          setItemModalOpen(true);
                        }}
                      >
                        {t('system.dictAddItem')}
                      </Button>,
                    ]
                  : []
              }
              search={false}
              options={{ reload: false }}
              rowKey="id"
              columns={resizableItemColumns}
              components={itemTableComponents}
              dataSource={activeType?.items ?? []}
              pagination={false}
              size="small"
              locale={{ emptyText: <Empty description={t('system.dictItemsEmpty')} /> }}
            />
          </Col>
        </Row>

        {typeModalOpen && (
          <DictionaryTypeModal
            onClose={() => setTypeModalOpen(false)}
            onCreated={(code) => {
              setSelectedCode(code);
              setTypeModalOpen(false);
            }}
          />
        )}

        {itemModalOpen && activeType && (
          <DictionaryItemModal
            key={editingItem ? `${editingItem.id}:${editingItem.rowVersion}` : 'new'}
            typeCode={activeType.code}
            editingItem={editingItem}
            onClose={() => {
              setItemModalOpen(false);
              setEditingItem(null);
            }}
            onReloadItem={handleReloadItemConflict}
          />
        )}
      </div>
    </PageContainer>
  );
};
