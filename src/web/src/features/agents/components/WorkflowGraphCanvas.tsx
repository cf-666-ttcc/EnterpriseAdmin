import React, { useMemo, useState } from 'react';
import { App as AntdApp, Button, Collapse, Space, Tag, Typography } from 'antd';
import { CopyOutlined } from '@ant-design/icons';
import { useI18n } from '@/shared/i18n';
import type {
  AgentWorkflowGraphDto,
  AgentWorkflowPattern,
  AgentWorkflowStageStateDto,
} from '../types';

export interface WorkflowGraphCanvasProps {
  pattern: AgentWorkflowPattern | string;
  graph: AgentWorkflowGraphDto;
  stages?: AgentWorkflowStageStateDto[];
  selectedNodeId?: string | null;
  onSelectNode?: (nodeId: string) => void;
  mermaidSource?: string | null;
  compact?: boolean;
}

interface PositionedNode {
  nodeId: string;
  displayName: string;
  agentSlug: string;
  x: number;
  y: number;
  w: number;
  h: number;
  status: string;
  durationMs: number | null;
  hasApprovalGateBefore: boolean;
}

interface EdgeSegment {
  key: string;
  x1: number;
  y1: number;
  x2: number;
  y2: number;
  label?: string | null;
  dashed?: boolean;
  loopBack?: boolean;
}

function getStatusPalette(status: string): {
  stroke: string;
  fill: string;
  dot: string;
} {
  switch (status) {
    case 'Running':
      return {
        stroke: 'var(--wf-running-stroke)',
        fill: 'var(--wf-running-fill)',
        dot: 'var(--wf-running-dot)',
      };
    case 'WaitingApproval':
      return {
        stroke: 'var(--wf-waiting-stroke)',
        fill: 'var(--wf-waiting-fill)',
        dot: 'var(--wf-waiting-dot)',
      };
    case 'Completed':
      return {
        stroke: 'var(--wf-completed-stroke)',
        fill: 'var(--wf-completed-fill)',
        dot: 'var(--wf-completed-dot)',
      };
    case 'Failed':
      return {
        stroke: 'var(--wf-failed-stroke)',
        fill: 'var(--wf-failed-fill)',
        dot: 'var(--wf-failed-dot)',
      };
    default:
      return {
        stroke: 'var(--wf-pending-stroke)',
        fill: 'var(--wf-pending-fill)',
        dot: 'var(--wf-pending-dot)',
      };
  }
}

function buildFallbackMermaid(pattern: string, graph: AgentWorkflowGraphDto): string {
  const lines = ['flowchart LR'];
  if (graph.nodes.length === 0) return lines.join('\n');

  for (const node of graph.nodes) {
    const safeLabel = node.displayName.replace(/"/g, "'");
    lines.push(`  ${node.nodeId}["${safeLabel} (${node.agentSlug})"]`);
  }

  if (pattern === 'Sequential') {
    for (let i = 0; i < graph.nodes.length; i += 1) {
      const curr = graph.nodes[i]!;
      const prev = i > 0 ? graph.nodes[i - 1]! : null;
      if (curr.requireApprovalBefore) {
        const gateId = `gate_${curr.nodeId}`;
        lines.push(`  ${gateId}{"HITL Approval"}`);
        if (prev) {
          lines.push(`  ${prev.nodeId} --> ${gateId}`);
        }
        lines.push(`  ${gateId} --> ${curr.nodeId}`);
      } else if (prev) {
        lines.push(`  ${prev.nodeId} --> ${curr.nodeId}`);
      }
    }
  } else if (pattern === 'Concurrent') {
    lines.push('  input(("Input"))');
    lines.push('  merge(("Aggregate"))');
    for (const node of graph.nodes) {
      lines.push(`  input --> ${node.nodeId}`);
      lines.push(`  ${node.nodeId} --> merge`);
    }
  } else if (pattern === 'Handoff') {
    if (graph.edges.length > 0) {
      for (const edge of graph.edges) {
        const label = edge.conditionLabel ? `|${edge.conditionLabel.replace(/\|/g, '/')}|` : '';
        lines.push(`  ${edge.fromNodeId} -->${label} ${edge.toNodeId}`);
      }
    } else if (graph.nodes.length > 1) {
      const root = graph.nodes[0]!;
      for (let i = 1; i < graph.nodes.length; i += 1) {
        lines.push(`  ${root.nodeId} <--> ${graph.nodes[i]!.nodeId}`);
      }
    }
  } else if (pattern === 'Magentic') {
    const manager = graph.nodes[0]!;
    const specialists = graph.nodes.slice(1);
    if (graph.requirePlanSignoff) {
      lines.push('  plan_signoff{"Plan Sign-off"}');
      lines.push(`  ${manager.nodeId} --> plan_signoff`);
      for (const spec of specialists) {
        lines.push(`  plan_signoff <--> ${spec.nodeId}`);
      }
    } else {
      for (const spec of specialists) {
        lines.push(`  ${manager.nodeId} <--> ${spec.nodeId}`);
      }
    }
  } else if (pattern === 'WriterCritic') {
    const writer = graph.nodes[0]!;
    const critic = graph.nodes[1];
    const summary = graph.nodes[2];
    if (critic) {
      lines.push(`  ${writer.nodeId} --> ${critic.nodeId}`);
      lines.push(`  ${critic.nodeId} -.->|Revise| ${writer.nodeId}`);
      if (summary) {
        lines.push(`  ${critic.nodeId} -->|Approved| ${summary.nodeId}`);
      }
    }
  } else {
    lines.push('  orchestrator(("GroupChat"))');
    for (const node of graph.nodes) {
      lines.push(`  orchestrator <--> ${node.nodeId}`);
    }
  }

  return lines.join('\n');
}

function truncateText(text: string, maxLen: number): string {
  return text.length > maxLen ? `${text.slice(0, maxLen - 1)}…` : text;
}

export const WorkflowGraphCanvas: React.FC<WorkflowGraphCanvasProps> = ({
  pattern,
  graph,
  stages,
  selectedNodeId,
  onSelectNode,
  mermaidSource,
  compact = false,
}) => {
  const { t } = useI18n();
  const { message } = AntdApp.useApp();
  const [copied, setCopied] = useState(false);

  const stageByNodeId = useMemo(() => {
    const map = new Map<string, AgentWorkflowStageStateDto>();
    for (const st of stages ?? []) {
      map.set(st.nodeId, st);
    }
    return map;
  }, [stages]);

  const layout = useMemo(() => {
    const nodes = graph.nodes ?? [];
    const nodeW = compact ? 156 : 176;
    const nodeH = compact ? 64 : 74;
    const positioned: PositionedNode[] = [];
    const edges: EdgeSegment[] = [];
    const gates: { key: string; cx: number; cy: number; targetNodeId: string; status: string }[] = [];
    const hubs: { key: string; cx: number; cy: number; label: string }[] = [];

    if (nodes.length === 0) {
      return { width: 420, height: 110, positioned, edges, gates, hubs };
    }

    if (pattern === 'Sequential') {
      let cursorX = 24;
      const centerY = compact ? 56 : 64;
      let prevRightX: number | null = null;

      for (const node of nodes) {
        const st = stageByNodeId.get(node.nodeId);
        const status = st?.status ?? 'Pending';
        const hasGate = Boolean(node.requireApprovalBefore);

        if (hasGate) {
          const gateCx = cursorX + 26;
          if (prevRightX !== null) {
            edges.push({
              key: `pre-gate-${node.nodeId}`,
              x1: prevRightX,
              y1: centerY,
              x2: gateCx - 16,
              y2: centerY,
            });
          }
          gates.push({
            key: `gate-${node.nodeId}`,
            cx: gateCx,
            cy: centerY,
            targetNodeId: node.nodeId,
            status,
          });
          const nextNodeX = gateCx + 42;
          edges.push({
            key: `post-gate-${node.nodeId}`,
            x1: gateCx + 16,
            y1: centerY,
            x2: nextNodeX,
            y2: centerY,
          });
          cursorX = nextNodeX;
        } else if (prevRightX !== null) {
          edges.push({
            key: `edge-to-${node.nodeId}`,
            x1: prevRightX,
            y1: centerY,
            x2: cursorX,
            y2: centerY,
          });
        }

        positioned.push({
          nodeId: node.nodeId,
          displayName: node.displayName,
          agentSlug: node.agentSlug,
          x: cursorX,
          y: centerY - nodeH / 2,
          w: nodeW,
          h: nodeH,
          status,
          durationMs: st?.durationMs ?? null,
          hasApprovalGateBefore: hasGate,
        });

        prevRightX = cursorX + nodeW;
        cursorX = prevRightX + 44;
      }

      return {
        width: Math.max(460, cursorX),
        height: compact ? 116 : 132,
        positioned,
        edges,
        gates,
        hubs,
      };
    }

    if (pattern === 'Concurrent') {
      const gapY = 20;
      const totalH = nodes.length * nodeH + Math.max(0, nodes.length - 1) * gapY;
      const padY = 20;
      const height = Math.max(132, totalH + padY * 2);
      const midY = height / 2;
      const startHubX = 48;
      const nodeX = 148;
      const mergeHubX = nodeX + nodeW + 100;

      hubs.push({ key: 'input', cx: startHubX, cy: midY, label: t('agents.workflowsHubInput') });
      hubs.push({ key: 'merge', cx: mergeHubX, cy: midY, label: t('agents.workflowsHubAggregate') });

      nodes.forEach((node, idx) => {
        const y = padY + idx * (nodeH + gapY);
        const cy = y + nodeH / 2;
        const st = stageByNodeId.get(node.nodeId);
        positioned.push({
          nodeId: node.nodeId,
          displayName: node.displayName,
          agentSlug: node.agentSlug,
          x: nodeX,
          y,
          w: nodeW,
          h: nodeH,
          status: st?.status ?? 'Pending',
          durationMs: st?.durationMs ?? null,
          hasApprovalGateBefore: false,
        });
        edges.push({
          key: `in-${node.nodeId}`,
          x1: startHubX + 22,
          y1: midY,
          x2: nodeX,
          y2: cy,
        });
        edges.push({
          key: `out-${node.nodeId}`,
          x1: nodeX + nodeW,
          y1: cy,
          x2: mergeHubX - 22,
          y2: midY,
        });
      });

      return { width: mergeHubX + 52, height, positioned, edges, gates, hubs };
    }

    if (pattern === 'Handoff') {
      const root = nodes[0]!;
      const rest = nodes.slice(1);
      const gapY = 20;
      const rightCount = Math.max(1, rest.length);
      const totalH = rightCount * nodeH + Math.max(0, rightCount - 1) * gapY;
      const padY = 22;
      const height = Math.max(132, totalH + padY * 2);
      const rootX = 28;
      const rootY = height / 2 - nodeH / 2;
      const rightX = rootX + nodeW + 116;

      const rootSt = stageByNodeId.get(root.nodeId);
      positioned.push({
        nodeId: root.nodeId,
        displayName: root.displayName,
        agentSlug: root.agentSlug,
        x: rootX,
        y: rootY,
        w: nodeW,
        h: nodeH,
        status: rootSt?.status ?? 'Pending',
        durationMs: rootSt?.durationMs ?? null,
        hasApprovalGateBefore: false,
      });

      rest.forEach((node, idx) => {
        const y = padY + idx * (nodeH + gapY);
        const st = stageByNodeId.get(node.nodeId);
        positioned.push({
          nodeId: node.nodeId,
          displayName: node.displayName,
          agentSlug: node.agentSlug,
          x: rightX,
          y,
          w: nodeW,
          h: nodeH,
          status: st?.status ?? 'Pending',
          durationMs: st?.durationMs ?? null,
          hasApprovalGateBefore: false,
        });
      });

      const byId = new Map(positioned.map((n) => [n.nodeId, n]));
      if (graph.edges.length > 0) {
        graph.edges.forEach((e, idx) => {
          const from = byId.get(e.fromNodeId);
          const to = byId.get(e.toNodeId);
          if (!from || !to) return;
          const goingRight = to.x >= from.x;
          edges.push({
            key: `handoff-${idx}-${e.fromNodeId}-${e.toNodeId}`,
            x1: goingRight ? from.x + from.w : from.x,
            y1: from.y + from.h / 2,
            x2: goingRight ? to.x : to.x + to.w,
            y2: to.y + to.h / 2,
            label: e.conditionLabel,
          });
        });
      } else {
        for (const specialist of rest) {
          const to = byId.get(specialist.nodeId)!;
          edges.push({
            key: `handoff-auto-${specialist.nodeId}`,
            x1: rootX + nodeW,
            y1: rootY + nodeH / 2,
            x2: to.x,
            y2: to.y + to.h / 2,
            dashed: true,
          });
        }
      }

      return { width: rightX + nodeW + 32, height, positioned, edges, gates, hubs };
    }

    if (pattern === 'Magentic') {
      const manager = nodes[0]!;
      const specialists = nodes.slice(1);
      const gapY = 20;
      const rightCount = Math.max(1, specialists.length);
      const totalH = rightCount * nodeH + Math.max(0, rightCount - 1) * gapY;
      const padY = 22;
      const height = Math.max(142, totalH + padY * 2);
      const managerX = 24;
      const managerY = height / 2 - nodeH / 2;
      const managerSt = stageByNodeId.get(manager.nodeId);

      positioned.push({
        nodeId: manager.nodeId,
        displayName: manager.displayName,
        agentSlug: manager.agentSlug,
        x: managerX,
        y: managerY,
        w: nodeW,
        h: nodeH,
        status: managerSt?.status ?? 'Pending',
        durationMs: managerSt?.durationMs ?? null,
        hasApprovalGateBefore: false,
      });

      const hasSignoff = Boolean(graph.requirePlanSignoff);
      const gateCx = managerX + nodeW + 52;
      const midY = height / 2;
      if (hasSignoff) {
        gates.push({
          key: 'magentic-plan-signoff',
          cx: gateCx,
          cy: midY,
          targetNodeId: manager.nodeId,
          status: managerSt?.status ?? 'Pending',
        });
        edges.push({
          key: 'magentic-mgr-to-gate',
          x1: managerX + nodeW,
          y1: midY,
          x2: gateCx - 16,
          y2: midY,
        });
      }

      const rightX = hasSignoff ? gateCx + 68 : managerX + nodeW + 108;
      specialists.forEach((node, idx) => {
        const y = padY + idx * (nodeH + gapY);
        const st = stageByNodeId.get(node.nodeId);
        positioned.push({
          nodeId: node.nodeId,
          displayName: node.displayName,
          agentSlug: node.agentSlug,
          x: rightX,
          y,
          w: nodeW,
          h: nodeH,
          status: st?.status ?? 'Pending',
          durationMs: st?.durationMs ?? null,
          hasApprovalGateBefore: false,
        });
        edges.push({
          key: `magentic-dispatch-${node.nodeId}`,
          x1: hasSignoff ? gateCx + 16 : managerX + nodeW,
          y1: midY,
          x2: rightX,
          y2: y + nodeH / 2,
          dashed: true,
        });
      });

      return { width: rightX + nodeW + 32, height, positioned, edges, gates, hubs };
    }

    if (pattern === 'WriterCritic') {
      const centerY = compact ? 52 : 58;
      let cursorX = 24;
      let prevRightX: number | null = null;

      nodes.forEach((node) => {
        const st = stageByNodeId.get(node.nodeId);
        if (prevRightX !== null) {
          edges.push({
            key: `wc-fwd-${node.nodeId}`,
            x1: prevRightX,
            y1: centerY,
            x2: cursorX,
            y2: centerY,
          });
        }
        positioned.push({
          nodeId: node.nodeId,
          displayName: node.displayName,
          agentSlug: node.agentSlug,
          x: cursorX,
          y: centerY - nodeH / 2,
          w: nodeW,
          h: nodeH,
          status: st?.status ?? 'Pending',
          durationMs: st?.durationMs ?? null,
          hasApprovalGateBefore: false,
        });
        prevRightX = cursorX + nodeW;
        cursorX = prevRightX + 52;
      });

      if (positioned.length >= 2) {
        const writer = positioned[0]!;
        const critic = positioned[1]!;
        edges.push({
          key: 'wc-feedback-loop',
          x1: critic.x + critic.w / 2,
          y1: critic.y + critic.h,
          x2: writer.x + writer.w / 2,
          y2: writer.y + writer.h,
          label: t('agents.workflowsLoopFeedbackLabel'),
          dashed: true,
          loopBack: true,
        });
      }

      return {
        width: Math.max(460, cursorX),
        height: compact ? 148 : 164,
        positioned,
        edges,
        gates,
        hubs,
      };
    }

    // GroupChat: Central orchestrator hub connected to all participant agents
    const gapY = 18;
    const totalH = nodes.length * nodeH + Math.max(0, nodes.length - 1) * gapY;
    const padY = 20;
    const height = Math.max(132, totalH + padY * 2);
    const hubCx = 68;
    const hubCy = height / 2;
    const nodeX = 188;

    hubs.push({ key: 'groupchat', cx: hubCx, cy: hubCy, label: t('agents.workflowsHubGroupChat') });
    nodes.forEach((node, idx) => {
      const y = padY + idx * (nodeH + gapY);
      const st = stageByNodeId.get(node.nodeId);
      positioned.push({
        nodeId: node.nodeId,
        displayName: node.displayName,
        agentSlug: node.agentSlug,
        x: nodeX,
        y,
        w: nodeW,
        h: nodeH,
        status: st?.status ?? 'Pending',
        durationMs: st?.durationMs ?? null,
        hasApprovalGateBefore: false,
      });
      edges.push({
        key: `gc-${node.nodeId}`,
        x1: hubCx + 26,
        y1: hubCy,
        x2: nodeX,
        y2: y + nodeH / 2,
        dashed: true,
      });
    });

    return { width: nodeX + nodeW + 36, height, positioned, edges, gates, hubs };
  }, [compact, graph.edges, graph.nodes, graph.requirePlanSignoff, pattern, stageByNodeId, t]);

  const effectiveMermaid = useMemo(
    () => (mermaidSource && mermaidSource.trim().length > 0 ? mermaidSource : buildFallbackMermaid(pattern, graph)),
    [graph, mermaidSource, pattern],
  );

  const handleCopyMermaid = async () => {
    try {
      await navigator.clipboard.writeText(effectiveMermaid);
      setCopied(true);
      message.success(t('agents.workflowsMermaidCopied'));
      setTimeout(() => setCopied(false), 1800);
    } catch {
      // Ignore clipboard failures in restricted test/browser contexts
    }
  };

  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 10 }}>
      <div
        data-testid="workflow-graph-canvas"
        className="aui-wf-canvas"
        style={{
          padding: compact ? 8 : 12,
        }}
      >
        <svg
          width="100%"
          height={layout.height}
          viewBox={`0 0 ${layout.width} ${layout.height}`}
          style={{ minWidth: Math.min(layout.width, 520), display: 'block' }}
        >
          <defs>
            <marker
              id="wf-arrow"
              markerWidth="8"
              markerHeight="8"
              refX="7"
              refY="3"
              orient="auto"
              markerUnits="strokeWidth"
            >
              <path d="M0,0 L0,6 L7,3 z" fill="var(--wf-arrow-fill)" />
            </marker>
          </defs>

          {layout.edges.map((edge) => {
            const midX = (edge.x1 + edge.x2) / 2;
            const midY = (edge.y1 + edge.y2) / 2;
            const pathD = edge.loopBack
              ? `M ${edge.x1} ${edge.y1} C ${edge.x1} ${edge.y1 + 42}, ${edge.x2} ${edge.y2 + 42}, ${edge.x2} ${edge.y2}`
              : `M ${edge.x1} ${edge.y1} C ${midX} ${edge.y1}, ${midX} ${edge.y2}, ${edge.x2} ${edge.y2}`;
            const labelY = edge.loopBack ? Math.max(edge.y1, edge.y2) + 46 : midY - 6;
            return (
              <g key={edge.key}>
                <path
                  d={pathD}
                  fill="none"
                  stroke={edge.loopBack ? 'var(--wf-loop-stroke)' : 'var(--wf-edge-stroke)'}
                  strokeWidth={1.6}
                  strokeDasharray={edge.dashed ? '4 4' : undefined}
                  markerEnd="url(#wf-arrow)"
                />
                {edge.label ? (
                  <text
                    x={midX}
                    y={labelY}
                    textAnchor="middle"
                    fontSize={10}
                    fill={edge.loopBack ? 'var(--wf-loop-label)' : 'var(--wf-edge-label)'}
                  >
                    {truncateText(edge.label, 18)}
                  </text>
                ) : null}
              </g>
            );
          })}

          {layout.hubs.map((hub) => (
            <g key={hub.key}>
              <circle
                cx={hub.cx}
                cy={hub.cy}
                r={22}
                fill="var(--wf-hub-fill)"
                stroke="var(--wf-hub-stroke)"
                strokeWidth={1.5}
              />
              <text
                x={hub.cx}
                y={hub.cy + 4}
                textAnchor="middle"
                fontSize={10}
                fontWeight={600}
                fill="var(--wf-hub-fg)"
              >
                {hub.label}
              </text>
            </g>
          ))}

          {layout.gates.map((gate) => {
            const isWaiting = gate.status === 'WaitingApproval';
            return (
              <g
                key={gate.key}
                style={{ cursor: onSelectNode ? 'pointer' : 'default' }}
                onClick={() => onSelectNode?.(gate.targetNodeId)}
              >
                <polygon
                  points={`${gate.cx},${gate.cy - 15} ${gate.cx + 15},${gate.cy} ${gate.cx},${gate.cy + 15} ${gate.cx - 15},${gate.cy}`}
                  fill={isWaiting ? 'var(--wf-gate-wait-fill)' : 'var(--wf-gate-fill)'}
                  stroke={isWaiting ? 'var(--wf-gate-wait-stroke)' : 'var(--wf-gate-stroke)'}
                  strokeWidth={isWaiting ? 2.2 : 1.5}
                />
                <text
                  x={gate.cx}
                  y={gate.cy + 4}
                  textAnchor="middle"
                  fontSize={10}
                  fontWeight={700}
                  fill="var(--wf-gate-fg)"
                >
                  !
                </text>
                <text
                  x={gate.cx}
                  y={gate.cy + 29}
                  textAnchor="middle"
                  fontSize={9.5}
                  fill="var(--wf-gate-fg)"
                >
                  {t('agents.workflowsStageGateLabel')}
                </text>
              </g>
            );
          })}

          {layout.positioned.map((node) => {
            const palette = getStatusPalette(node.status);
            const isSelected = selectedNodeId === node.nodeId;
            return (
              <g
                key={node.nodeId}
                data-testid={`workflow-node-${node.nodeId}`}
                style={{ cursor: onSelectNode ? 'pointer' : 'default' }}
                onClick={() => onSelectNode?.(node.nodeId)}
              >
                <rect
                  x={node.x}
                  y={node.y}
                  width={node.w}
                  height={node.h}
                  rx={10}
                  fill={palette.fill}
                  stroke={isSelected ? 'var(--wf-node-selected)' : palette.stroke}
                  strokeWidth={isSelected ? 2.2 : 1.5}
                />
                {node.status === 'Running' ? (
                  <circle
                    cx={node.x + 14}
                    cy={node.y + 18}
                    r={7}
                    fill={palette.dot}
                    className="aui-wf-pulse-ring"
                  />
                ) : null}
                <circle cx={node.x + 14} cy={node.y + 18} r={4} fill={palette.dot} />
                <text
                  x={node.x + 24}
                  y={node.y + 22}
                  fontSize={12.5}
                  fontWeight={600}
                  fill="var(--wf-node-fg)"
                >
                  {truncateText(node.displayName, compact ? 15 : 17)}
                </text>
                <text
                  x={node.x + 12}
                  y={node.y + 42}
                  fontSize={10.5}
                  fill="var(--wf-node-muted)"
                  fontFamily="ui-monospace, SFMono-Regular, Menlo, monospace"
                >
                  {truncateText(node.agentSlug, compact ? 19 : 22)}
                </text>
                {node.durationMs !== null ? (
                  <text
                    x={node.x + node.w - 10}
                    y={node.y + node.h - 10}
                    textAnchor="end"
                    fontSize={9.5}
                    fill="var(--wf-node-muted)"
                  >
                    {`${(node.durationMs / 1000).toFixed(1)}s`}
                  </text>
                ) : null}
              </g>
            );
          })}
        </svg>
      </div>

      {!compact ? (
        <Collapse
          size="small"
          ghost
          items={[
            {
              key: 'mermaid',
              label: (
                <Space size={8}>
                  <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                    {t('agents.workflowsMermaidToggle')}
                  </Typography.Text>
                  <Tag style={{ margin: 0, fontSize: 11 }}>{t('agents.workflowsMermaidBadge')}</Tag>
                </Space>
              ),
              extra: (
                <Button
                  size="small"
                  type="text"
                  icon={<CopyOutlined />}
                  onClick={(e) => {
                    e.stopPropagation();
                    void handleCopyMermaid();
                  }}
                >
                  {copied ? t('agents.workflowsMermaidCopied') : t('agents.workflowsMermaidCopy')}
                </Button>
              ),
              children: (
                <pre
                  data-testid="workflow-mermaid-source"
                  style={{
                    margin: 0,
                    padding: 10,
                    borderRadius: 8,
                    background: '#18181b',
                    color: '#e4e4e7',
                    fontSize: 11.5,
                    overflowX: 'auto',
                  }}
                >
                  {effectiveMermaid}
                </pre>
              ),
            },
          ]}
        />
      ) : null}
    </div>
  );
};
