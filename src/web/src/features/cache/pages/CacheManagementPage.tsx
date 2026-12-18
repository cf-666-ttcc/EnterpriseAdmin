import React, { useCallback, useMemo, useState } from 'react';
import { PageContainer } from '@ant-design/pro-components/layout';
import {
  App as AntdApp,
  Button,
  Card,
  Empty,
  Popconfirm,
  Space,
  Table,
  Tag,
  Tooltip,
  Typography,
  type TableColumnsType,
} from 'antd';
import {
  AimOutlined,
  ClearOutlined,
  DeleteOutlined,
  EyeOutlined,
  FireOutlined,
  ReloadOutlined,
  ThunderboltOutlined,
} from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useAuth } from '@/app/providers/AuthContext';
import { brandKeys } from '@/app/providers/BrandContext';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { modulesKeys } from '@/features/modules/api/queryKeys';
import { dictionariesKeys, settingsKeys } from '@/features/system/api/queryKeys';
import { useResizableColumns } from '@/shared/hooks/useResizableColumns';
import { hasTranslation, useI18n } from '@/shared/i18n';
import { cacheApi } from '../api';
import { cacheKeys } from '../api/queryKeys';
import { CacheOverviewCards } from '../components/CacheOverviewCards';
import { CacheRegionPreviewDrawer } from '../components/CacheRegionPreviewDrawer';
import { CacheTargetEvictModal } from '../components/CacheTargetEvictModal';
import { CACHE_BUTTON_CODES } from '../constants/buttonCodes';
import type { CacheOperationResultDto, CacheRegionDto } from '../types';

export const CacheManagementPage: React.FC = () => {
  const { message, modal } = AntdApp.useApp();
  const { t } = useI18n();
  const { hasPermission, hasButton, refreshUser } = useAuth();
  const { formatDateTime } = useDisplayFormat();
  const qc = useQueryClient();

  const canManage =
    hasPermission('cache.manage') && hasButton(CACHE_BUTTON_CODES.MANAGE);

  const [previewRegion, setPreviewRegion] = useState<CacheRegionDto | null>(null);
  const [targetRegion, setTargetRegion] = useState<CacheRegionDto | null>(null);

  const resolveRegionName = useCallback((region: CacheRegionDto) => {
    const key = `cache.region.${region.key}.name`;
    return hasTranslation(key) ? t(key) : region.displayName;
  }, [t]);

  const resolveModuleName = useCallback((moduleKey: string) => {
    const key = `modules.name.${moduleKey}`;
    return hasTranslation(key) ? t(key) : moduleKey;
  }, [t]);

  const syncAfterCacheChange = useCallback(async (affectedRegions: readonly string[]) => {
    const tasks: Promise<unknown>[] = [
      qc.invalidateQueries({ queryKey: cacheKeys.overview }),
    ];
    if (affectedRegions.includes('system.dictionaries')) {
      tasks.push(qc.invalidateQueries({ queryKey: dictionariesKeys.all }));
    }
    if (affectedRegions.includes('system.public-brand')) {
      tasks.push(qc.invalidateQueries({ queryKey: brandKeys.public }));
      tasks.push(qc.invalidateQueries({ queryKey: settingsKeys.all }));
    }
    if (affectedRegions.includes('auth.modules')) {
      tasks.push(qc.invalidateQueries({ queryKey: modulesKeys.all }));
    }
    if (affectedRegions.some((r) => r.startsWith('auth.'))) {
      tasks.push(refreshUser());
    }
    await Promise.all(tasks);
  }, [qc, refreshUser]);

  const query = useQuery({
    queryKey: cacheKeys.overview,
    queryFn: ({ signal }) => cacheApi.getOverview(signal),
  });

  const evictRegionMutation = useMutation({
    mutationFn: (region: CacheRegionDto) => cacheApi.evictRegion(region.key),
    onSuccess: async (result, region) => {
      message.success(t('cache.msgEvictRegionSuccess', { name: resolveRegionName(region) }));
      await syncAfterCacheChange(result.affectedRegions);
    },
  });

  const warmupRegionMutation = useMutation({
    mutationFn: (region: CacheRegionDto) => cacheApi.warmupRegion(region.key),
    onSuccess: async (result, region) => {
      message.success(t('cache.msgWarmupRegionSuccess', { name: resolveRegionName(region) }));
      await syncAfterCacheChange(result.affectedRegions);
    },
  });

  const evictAllMutation = useMutation({
    mutationFn: () => cacheApi.evictAll(),
    onSuccess: async (result) => {
      message.success(t('cache.msgEvictAllSuccess', { count: result.affectedRegions.length }));
      await syncAfterCacheChange(result.affectedRegions);
    },
  });

  const warmupAllMutation = useMutation({
    mutationFn: () => cacheApi.warmupAll(),
    onSuccess: async (result) => {
      message.success(t('cache.msgWarmupAllSuccess', { count: result.affectedRegions.length }));
      await syncAfterCacheChange(result.affectedRegions);
    },
  });

  const confirmEvictAll = () => {
    modal.confirm({
      title: t('cache.evictAllModalTitle'),
      content: t('cache.evictAllModalDesc'),
      okText: t('cache.evictAllConfirm'),
      cancelText: t('common.cancel'),
      okButtonProps: { danger: true },
      onOk: () => evictAllMutation.mutateAsync(),
    });
  };

  const handleTargetEvicted = async (result: CacheOperationResultDto) => {
    await syncAfterCacheChange(result.affectedRegions);
  };

  const columns = useMemo<TableColumnsType<CacheRegionDto>>(
    () => [
      {
        title: t('cache.colRegion'),
        key: 'region',
        width: 260,
        render: (_, record) => (
          <Space orientation="vertical" size={2}>
            <Typography.Text strong>{resolveRegionName(record)}</Typography.Text>
            <Typography.Text type="secondary" style={{ fontSize: 12 }}>
              {record.key}
            </Typography.Text>
            <Tooltip title={record.autoInvalidationNote}>
              <Typography.Text type="secondary" style={{ fontSize: 12 }} ellipsis>
                {record.description}
              </Typography.Text>
            </Tooltip>
          </Space>
        ),
      },
      {
        title: t('cache.colModule'),
        dataIndex: 'moduleKey',
        key: 'moduleKey',
        width: 120,
        render: (moduleKey: string) => <Tag color="blue">{resolveModuleName(moduleKey)}</Tag>,
      },
      {
        title: t('cache.colTag'),
        dataIndex: 'tag',
        key: 'tag',
        width: 160,
        render: (tag: string) => <Typography.Text code>{tag}</Typography.Text>,
      },
      {
        title: t('cache.colTtl'),
        dataIndex: 'expirationMinutes',
        key: 'expirationMinutes',
        width: 100,
        render: (minutes: number) => t('cache.ttlMinutes', { minutes }),
      },
      {
        title: t('cache.colTraffic'),
        key: 'traffic',
        width: 150,
        render: (_, record) => (
          <Space orientation="vertical" size={2}>
            <Typography.Text style={{ fontSize: 12 }}>
              {record.hits} / {record.misses}
            </Typography.Text>
            {record.hitRatioPercent !== null && record.hitRatioPercent !== undefined ? (
              <Tag color={record.hitRatioPercent >= 80 ? 'success' : 'processing'}>
                {t('cache.hitRatio', { ratio: record.hitRatioPercent })}
              </Tag>
            ) : (
              <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                {t('cache.noTraffic')}
              </Typography.Text>
            )}
          </Space>
        ),
      },
      {
        title: t('cache.colEvictions'),
        key: 'evictions',
        width: 180,
        render: (_, record) => (
          <Space size={4} wrap>
            <Tag>{t('cache.autoEvictions', { count: record.autoEvictions })}</Tag>
            <Tag color="orange">{t('cache.manualEvictions', { count: record.manualEvictions })}</Tag>
            {record.supportsWarmup && (
              <Tag color="green">{t('cache.warmups', { count: record.warmups })}</Tag>
            )}
          </Space>
        ),
      },
      {
        title: t('cache.colLastManual'),
        key: 'lastManual',
        width: 200,
        render: (_, record) =>
          record.lastManualEvictedAtUtc ? (
            <Space orientation="vertical" size={0}>
              <Typography.Text style={{ fontSize: 12 }}>
                {record.lastManualEvictedBy || '-'}
              </Typography.Text>
              <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                {formatDateTime(record.lastManualEvictedAtUtc)}
              </Typography.Text>
            </Space>
          ) : (
            '-'
          ),
      },
      {
        title: t('common.actions'),
        key: 'actions',
        width: 280,
        fixed: 'right',
        render: (_, record) => (
          <Space size={4} wrap>
            {record.supportsPreview && (
              <Button
                type="link"
                size="small"
                icon={<EyeOutlined />}
                data-testid={`cache-preview-${record.key}`}
                onClick={() => setPreviewRegion(record)}
              >
                {t('cache.actionPreview')}
              </Button>
            )}
            {canManage && record.supportsTargetEviction && (
              <Button
                type="link"
                size="small"
                icon={<AimOutlined />}
                data-testid={`cache-evict-target-${record.key}`}
                onClick={() => setTargetRegion(record)}
              >
                {t('cache.actionEvictTarget')}
              </Button>
            )}
            {canManage && record.supportsWarmup && (
              <Button
                type="link"
                size="small"
                icon={<FireOutlined />}
                loading={
                  warmupRegionMutation.isPending &&
                  warmupRegionMutation.variables?.key === record.key
                }
                data-testid={`cache-warmup-${record.key}`}
                onClick={() => warmupRegionMutation.mutate(record)}
              >
                {t('cache.actionWarmup')}
              </Button>
            )}
            {canManage && (
              <Popconfirm
                title={t('cache.evictRegionConfirm', { name: resolveRegionName(record) })}
                description={record.evictionWarning ?? undefined}
                okText={t('common.confirm')}
                cancelText={t('common.cancel')}
                okButtonProps={{ danger: true }}
                onConfirm={() => evictRegionMutation.mutateAsync(record)}
              >
                <Button
                  type="link"
                  danger
                  size="small"
                  icon={<DeleteOutlined />}
                  loading={
                    evictRegionMutation.isPending &&
                    evictRegionMutation.variables?.key === record.key
                  }
                  data-testid={`cache-evict-${record.key}`}
                >
                  {t('cache.actionEvictRegion')}
                </Button>
              </Popconfirm>
            )}
          </Space>
        ),
      },
    ],
    [
      canManage,
      evictRegionMutation,
      formatDateTime,
      resolveModuleName,
      resolveRegionName,
      t,
      warmupRegionMutation,
    ],
  );

  const { columns: resizableColumns, components: tableComponents } = useResizableColumns(columns, {
    tableKey: 'cache.regions',
  });

  return (
    <PageContainer
      title={<h1>{t('cache.title')}</h1>}
      content={t('cache.subtitle')}
      extra={
        <Space wrap>
          <Button
            icon={<ReloadOutlined />}
            loading={query.isFetching}
            onClick={() => void query.refetch()}
          >
            {t('common.refresh')}
          </Button>
          {canManage && (
            <>
              <Button
                icon={<ThunderboltOutlined />}
                loading={warmupAllMutation.isPending}
                data-testid="cache-warmup-all-btn"
                onClick={() => warmupAllMutation.mutate()}
              >
                {t('cache.warmupAll')}
              </Button>
              <Button
                danger
                icon={<ClearOutlined />}
                loading={evictAllMutation.isPending}
                data-testid="cache-evict-all-btn"
                onClick={confirmEvictAll}
              >
                {t('cache.evictAll')}
              </Button>
            </>
          )}
        </Space>
      }
    >
      <div className="page-stack" data-testid="cache-management-page">
        <CacheOverviewCards backend={query.data?.backend} loading={query.isLoading} />

        <Card title={t('cache.tableTitle')}>
          <Table<CacheRegionDto>
            rowKey="key"
            columns={resizableColumns}
            components={tableComponents}
            dataSource={query.data?.regions ?? []}
            loading={query.isLoading || query.isFetching}
            pagination={false}
            scroll={{ x: 1380 }}
            locale={{ emptyText: <Empty description={t('cache.empty')} /> }}
          />
        </Card>

        <CacheRegionPreviewDrawer
          region={previewRegion}
          resolveRegionName={resolveRegionName}
          onClose={() => setPreviewRegion(null)}
        />

        <CacheTargetEvictModal
          region={targetRegion}
          resolveRegionName={resolveRegionName}
          onClose={() => setTargetRegion(null)}
          onEvicted={handleTargetEvicted}
        />
      </div>
    </PageContainer>
  );
};
