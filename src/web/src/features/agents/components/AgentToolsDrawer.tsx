import React, { useMemo, useState } from 'react';
import { Alert, Card, Drawer, Empty, Input, Segmented, Space, Tag, Typography } from 'antd';
import { LockOutlined, SafetyCertificateOutlined, ThunderboltOutlined } from '@ant-design/icons';
import { useI18n } from '@/shared/i18n';
import type { AgentToolInfoDto } from '../types';

interface AgentToolsDrawerProps {
  open: boolean;
  tools: AgentToolInfoDto[];
  onClose: () => void;
}

type ToolFilterMode = 'all' | 'readonly' | 'approval' | 'mcp';

export const AgentToolsDrawer: React.FC<AgentToolsDrawerProps> = ({ open, tools, onClose }) => {
  const { t } = useI18n();
  const [keyword, setKeyword] = useState('');
  const [filterMode, setFilterMode] = useState<ToolFilterMode>('all');

  const counts = useMemo(() => {
    let readOnly = 0;
    let approval = 0;
    let mcp = 0;
    for (const tool of tools) {
      if (tool.requiresApproval) approval += 1;
      else readOnly += 1;
      if (tool.source.startsWith('mcp:')) mcp += 1;
    }
    return { all: tools.length, readOnly, approval, mcp };
  }, [tools]);

  const filteredTools = useMemo(() => {
    const q = keyword.trim().toLowerCase();
    return tools.filter((tool) => {
      if (filterMode === 'readonly' && tool.requiresApproval) return false;
      if (filterMode === 'approval' && !tool.requiresApproval) return false;
      if (filterMode === 'mcp' && !tool.source.startsWith('mcp:')) return false;
      if (!q) return true;
      return (
        tool.name.toLowerCase().includes(q)
        || tool.description.toLowerCase().includes(q)
        || (tool.requiredPermission ?? '').toLowerCase().includes(q)
        || tool.category.toLowerCase().includes(q)
      );
    });
  }, [filterMode, keyword, tools]);

  return (
    <Drawer
      title={t('agents.toolsDrawerTitle')}
      open={open}
      onClose={onClose}
      size={540}
    >
      {tools.length === 0 ? (
        <Empty description={t('agents.toolsEmpty')} />
      ) : (
        <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
          {tools.length > 16 && (
            <Alert
              type="info"
              showIcon
              icon={<ThunderboltOutlined />}
              title={t('agents.toolsDynamicCatalogNotice', { count: tools.length })}
            />
          )}

          <Input.Search
            allowClear
            value={keyword}
            onChange={(e) => setKeyword(e.target.value)}
            placeholder={t('agents.toolsSearchPlaceholder')}
            data-testid="agent-tools-search"
          />

          <Segmented
            block
            size="small"
            value={filterMode}
            onChange={(val) => setFilterMode(val as ToolFilterMode)}
            options={[
              { label: t('agents.toolsFilterAll', { count: counts.all }), value: 'all' },
              { label: t('agents.toolsFilterReadOnly', { count: counts.readOnly }), value: 'readonly' },
              { label: t('agents.toolsFilterApproval', { count: counts.approval }), value: 'approval' },
              ...(counts.mcp > 0
                ? [{ label: t('agents.toolsFilterMcp', { count: counts.mcp }), value: 'mcp' }]
                : []),
            ]}
          />

          {filteredTools.length === 0 ? (
            <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description={t('agents.toolsEmpty')} />
          ) : (
            filteredTools.map((tool) => {
              const isMcp = tool.source.startsWith('mcp:');
              return (
                <Card key={tool.name} size="small">
                  <Space orientation="vertical" size={4} style={{ width: '100%' }}>
                    <Space wrap style={{ width: '100%', justifyContent: 'space-between' }}>
                      <Typography.Text strong code>
                        {tool.name}
                      </Typography.Text>
                      <Space size={4} wrap>
                        <Tag color={isMcp ? 'purple' : 'default'}>
                          {isMcp ? tool.source : t('agents.toolSourceBuiltinTag')}
                        </Tag>
                        <Tag>{tool.category}</Tag>
                        {tool.requiresApproval ? (
                          <Tag color="warning" icon={<SafetyCertificateOutlined />}>
                            {t('agents.toolRequiresApprovalTag')}
                          </Tag>
                        ) : (
                          <Tag color="success">{t('agents.toolReadOnlyTag')}</Tag>
                        )}
                      </Space>
                    </Space>
                    <Typography.Paragraph style={{ marginBottom: 4 }}>
                      {tool.description}
                    </Typography.Paragraph>
                    <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                      <LockOutlined style={{ marginRight: 4 }} />
                      {tool.requiredPermission
                        ? t('agents.toolPermissionLabel', { permission: tool.requiredPermission })
                        : t('agents.toolPermissionSelf')}
                    </Typography.Text>
                  </Space>
                </Card>
              );
            })
          )}
        </Space>
      )}
    </Drawer>
  );
};
