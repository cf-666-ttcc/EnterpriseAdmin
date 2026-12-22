import React, { useMemo } from 'react';
import { Empty, Space, Tag, Tooltip, Typography, theme } from 'antd';
import { useI18n } from '@/shared/i18n';
import type { CorrelationFlowGraphDto, CorrelationFlowNodeDto } from '../types';

interface LogFlowGraphProps {
  graph: CorrelationFlowGraphDto;
  selectedNodeId?: string | null;
  onSelectNode?: (node: CorrelationFlowNodeDto | null) => void;
}

const NODE_WIDTH = 188;
const NODE_HEIGHT = 64;
const COL_GAP = 84;
const ROW_GAP = 22;
const PAD_X = 24;
const PAD_Y = 44;

const KIND_ACCENT: Record<string, string> = {
  client: '#3b82f6',
  actor: '#8b5cf6',
  session: '#6366f1',
  endpoint: '#0ea5e9',
  operation: '#06b6d4',
  policy: '#f59e0b',
  data: '#10b981',
  permission: '#ec4899',
  outbound: '#f97316',
  systemevent: '#14b8a6',
  exception: '#ef4444',
};

interface PositionedNode {
  node: CorrelationFlowNodeDto;
  x: number;
  y: number;
}

export const LogFlowGraph: React.FC<LogFlowGraphProps> = ({
  graph,
  selectedNodeId,
  onSelectNode,
}) => {
  const { t } = useI18n();
  const { token } = theme.useToken();

  const layout = useMemo(() => {
    const layers = new Map<number, CorrelationFlowNodeDto[]>();
    for (const node of graph.nodes) {
      const list = layers.get(node.layer) ?? [];
      list.push(node);
      layers.set(node.layer, list);
    }

    const sortedLayers = Array.from(layers.keys()).sort((a, b) => a - b);
    const maxRows = Math.max(1, ...Array.from(layers.values()).map((l) => l.length));
    const width = Math.max(
      560,
      PAD_X * 2 + sortedLayers.length * NODE_WIDTH + Math.max(0, sortedLayers.length - 1) * COL_GAP,
    );
    const height = Math.max(
      240,
      PAD_Y + maxRows * NODE_HEIGHT + Math.max(0, maxRows - 1) * ROW_GAP + 24,
    );

    const positioned = new Map<string, PositionedNode>();
    sortedLayers.forEach((layerNum, colIndex) => {
      const nodesInLayer = layers.get(layerNum) ?? [];
      const colHeight =
        nodesInLayer.length * NODE_HEIGHT + Math.max(0, nodesInLayer.length - 1) * ROW_GAP;
      const startY = PAD_Y + (height - PAD_Y - 24 - colHeight) / 2;
      nodesInLayer.forEach((node, rowIndex) => {
        positioned.set(node.id, {
          node,
          x: PAD_X + colIndex * (NODE_WIDTH + COL_GAP),
          y: startY + rowIndex * (NODE_HEIGHT + ROW_GAP),
        });
      });
    });

    return { sortedLayers, positioned, width, height };
  }, [graph.nodes]);

  if (!graph.nodes.length) {
    return <Empty description={t('logging.flowEmpty')} />;
  }

  return (
    <div style={{ width: '100%' }}>
      <div
        style={{
          display: 'flex',
          justifyContent: 'space-between',
          alignItems: 'center',
          marginBottom: 8,
          flexWrap: 'wrap',
          gap: 8,
        }}
      >
        <Space size={6} wrap>
          <Tag color="blue">{t('logging.flowLegendClient')}</Tag>
          <Tag color="cyan">{t('logging.flowLegendEndpoint')}</Tag>
          <Tag color="gold">{t('logging.flowLegendPolicy')}</Tag>
          <Tag color="green">{t('logging.flowLegendData')}</Tag>
          <Tag color="volcano">{t('logging.flowLegendOutbound')}</Tag>
          <Tag color="cyan">{t('logging.flowLegendSystemEvent')}</Tag>
          <Tag color="red">{t('logging.flowLegendException')}</Tag>
        </Space>
        {selectedNodeId && onSelectNode ? (
          <Typography.Link onClick={() => onSelectNode(null)}>
            {t('logging.flowClearSelection')}
          </Typography.Link>
        ) : null}
      </div>

      <div
        style={{
          overflowX: 'auto',
          border: `1px solid ${token.colorBorderSecondary}`,
          borderRadius: token.borderRadiusLG,
          background: token.colorBgLayout,
        }}
      >
        <svg
          width={layout.width}
          height={layout.height}
          role="img"
          aria-label={t('logging.flowGraphTitle')}
          style={{ display: 'block' }}
        >
          <defs>
            <marker
              id="log-flow-arrow"
              viewBox="0 0 10 10"
              refX="9"
              refY="5"
              markerWidth="7"
              markerHeight="7"
              orient="auto-start-reverse"
            >
              <path d="M 0 1 L 10 5 L 0 9 z" fill={token.colorTextTertiary} />
            </marker>
            <marker
              id="log-flow-arrow-err"
              viewBox="0 0 10 10"
              refX="9"
              refY="5"
              markerWidth="7"
              markerHeight="7"
              orient="auto-start-reverse"
            >
              <path d="M 0 1 L 10 5 L 0 9 z" fill={token.colorError} />
            </marker>
          </defs>

          {/* Column headers */}
          {layout.sortedLayers.map((layerNum, idx) => {
            const colX = PAD_X + idx * (NODE_WIDTH + COL_GAP) + NODE_WIDTH / 2;
            const layerKey = `logging.flowLayer.${layerNum}`;
            const rawLabel = t(layerKey);
            const label = rawLabel === layerKey ? `L${layerNum}` : rawLabel;
            return (
              <text
                key={`layer-${layerNum}`}
                x={colX}
                y={22}
                textAnchor="middle"
                fontSize={12}
                fontWeight={600}
                fill={token.colorTextSecondary}
              >
                {label}
              </text>
            );
          })}

          {/* Directed edges */}
          {graph.edges.map((edge) => {
            const src = layout.positioned.get(edge.source);
            const dst = layout.positioned.get(edge.target);
            if (!src || !dst) return null;

            const x1 = src.x + NODE_WIDTH;
            const y1 = src.y + NODE_HEIGHT / 2;
            const x2 = dst.x;
            const y2 = dst.y + NODE_HEIGHT / 2;
            const cx = (x1 + x2) / 2;
            const hasErr = edge.errorCount > 0;
            const isRelated =
              !selectedNodeId || edge.source === selectedNodeId || edge.target === selectedNodeId;
            const strokeColor = hasErr ? token.colorError : token.colorTextTertiary;
            const d = `M ${x1} ${y1} C ${cx} ${y1}, ${cx} ${y2}, ${x2} ${y2}`;
            const edgeText =
              edge.avgDurationMs !== null && edge.avgDurationMs !== undefined
                ? `${edge.count}× · ${edge.avgDurationMs}ms`
                : `${edge.count}×`;

            return (
              <g key={edge.id} opacity={isRelated ? 1 : 0.22}>
                <path
                  d={d}
                  fill="none"
                  stroke={strokeColor}
                  strokeWidth={hasErr ? 2 : 1.5}
                  markerEnd={hasErr ? 'url(#log-flow-arrow-err)' : 'url(#log-flow-arrow)'}
                />
                <text
                  x={cx}
                  y={(y1 + y2) / 2 - 5}
                  textAnchor="middle"
                  fontSize={11}
                  fill={hasErr ? token.colorError : token.colorTextSecondary}
                >
                  {edgeText}
                </text>
              </g>
            );
          })}

          {/* Nodes */}
          {Array.from(layout.positioned.values()).map(({ node, x, y }) => {
            const accent =
              node.errorCount > 0
                ? token.colorError
                : (KIND_ACCENT[node.kind.toLowerCase()] ?? token.colorPrimary);
            const isSelected = selectedNodeId === node.id;
            const title = node.label.length > 22 ? `${node.label.slice(0, 22)}…` : node.label;
            const meta =
              node.errorCount > 0
                ? `${node.eventCount} · ${node.errorCount} err`
                : `${node.eventCount}`;

            return (
              <Tooltip
                key={node.id}
                title={`${node.label} (${node.kind}) · ${t('logging.eventsCount', { count: node.eventCount })}`}
              >
                <g
                  transform={`translate(${x}, ${y})`}
                  style={{ cursor: onSelectNode ? 'pointer' : 'default' }}
                  onClick={() => onSelectNode?.(isSelected ? null : node)}
                >
                  <rect
                    width={NODE_WIDTH}
                    height={NODE_HEIGHT}
                    rx={8}
                    fill={token.colorBgContainer}
                    stroke={isSelected ? token.colorPrimary : accent}
                    strokeWidth={isSelected ? 2.5 : 1.5}
                  />
                  <rect width={5} height={NODE_HEIGHT} rx={2} fill={accent} />
                  <text
                    x={14}
                    y={24}
                    fontSize={12}
                    fontWeight={600}
                    fill={token.colorText}
                  >
                    {title}
                  </text>
                  <text
                    x={14}
                    y={46}
                    fontSize={11}
                    fill={node.errorCount > 0 ? token.colorError : token.colorTextSecondary}
                  >
                    {node.kind} · {meta}
                  </text>
                </g>
              </Tooltip>
            );
          })}
        </svg>
      </div>
    </div>
  );
};
