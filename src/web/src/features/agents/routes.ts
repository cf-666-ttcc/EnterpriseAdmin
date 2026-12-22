import { page } from '@/app/router/featureRoute';

export const agentsFeature = {
  routes: [
    page(
      '/agents',
      'AgentWorkbenchPage',
      'agents.chat',
      () => import('./pages/AgentWorkbenchPage'),
      {
        title: 'AI 工作台',
        titleKey: 'agents.title',
        moduleKey: 'agents',
      },
    ),
    page(
      '/agents/definitions',
      'AgentDefinitionsPage',
      'agents.manage',
      () => import('./pages/AgentDefinitionsPage'),
      {
        title: '智能体管理',
        titleKey: 'agents.definitionsTitle',
        moduleKey: 'agents',
      },
    ),
    page(
      '/agents/workflows',
      'AgentWorkflowsPage',
      'agents.chat',
      () => import('./pages/AgentWorkflowsPage'),
      {
        title: '多智能体工作流',
        titleKey: 'agents.workflowsTitle',
        moduleKey: 'agents',
      },
    ),
    page(
      '/agents/digests',
      'AgentDigestsPage',
      'monitoring.read',
      () => import('./pages/AgentDigestsPage'),
      {
        title: '巡检日报',
        titleKey: 'agents.digestsTitle',
        moduleKey: 'agents',
      },
    ),
    page(
      '/agents/knowledge',
      'AgentKnowledgePage',
      'agents.chat',
      () => import('./pages/AgentKnowledgePage'),
      {
        title: '向量知识库',
        titleKey: 'agents.knowledgeTitle',
        moduleKey: 'agents',
      },
    ),
    page(
      '/agents/providers',
      'AgentProvidersPage',
      'agents.manage',
      () => import('./pages/AgentProvidersPage'),
      {
        title: '模型供应商',
        titleKey: 'agents.providersTitle',
        moduleKey: 'agents',
      },
    ),
    page(
      '/agents/mcp-servers',
      'AgentMcpServersPage',
      'agents.manage',
      () => import('./pages/AgentMcpServersPage'),
      {
        title: 'MCP 工具服务',
        titleKey: 'agents.mcpTitle',
        moduleKey: 'agents',
      },
    ),
    page(
      '/agents/skills',
      'AgentSkillsPage',
      'agents.manage',
      () => import('./pages/AgentSkillsPage'),
      {
        title: '运维手册库',
        titleKey: 'agents.skillsTitle',
        moduleKey: 'agents',
      },
    ),
    page(
      '/agents/guardrails',
      'AgentGuardrailsPage',
      'agents.manage',
      () => import('./pages/AgentGuardrailsPage'),
      {
        title: '安全策略护栏',
        titleKey: 'agents.guardrailsTitle',
        moduleKey: 'agents',
      },
    ),
  ],
  dashboardShortcuts: [
    {
      path: '/agents',
      name: 'AI 工作台',
      nameKey: 'agents.title',
      iconKey: 'RobotOutlined',
      permissionCode: 'agents.chat',
      moduleKey: 'agents',
    },
  ],
  dashboardCards: [
    {
      key: 'agents-overview',
      titleKey: 'dashboard.cardAiOverviewTitle',
      moduleKey: 'agents',
      requiredPermission: 'agents.chat',
      targetPath: '/agents',
      defaultOrder: 15,
      load: async () => ({
        default: (await import('./components/AgentOverviewCard')).AgentOverviewCard,
      }),
    },
  ],
};
