export const agentsKeys = {
  all: ['agents'] as const,
  catalog: ['agents', 'catalog'] as const,
  providers: ['agents', 'providers'] as const,
  mcpServers: ['agents', 'mcp-servers'] as const,
  skills: ['agents', 'skills'] as const,
  definitions: ['agents', 'definitions'] as const,
  definitionDetail: (id: string) => ['agents', 'definitions', id] as const,
  definitionRevisions: (id: string) => ['agents', 'definitions', id, 'revisions'] as const,
  toolingCatalog: ['agents', 'definitions', 'tooling-catalog'] as const,
  digests: ['agents', 'digests'] as const,
  digestDetail: (id: string) => ['agents', 'digests', id] as const,
  sessions: ['agents', 'sessions'] as const,
  sessionDetail: (id: string) => ['agents', 'sessions', id] as const,
  activeSessionRun: (id: string) => ['agents', 'sessions', id, 'active-run'] as const,
  runs: ['agents', 'runs'] as const,
  workflows: ['agents', 'workflows'] as const,
  workflowDetail: (id: string) => ['agents', 'workflows', id] as const,
  workflowRuns: (workflowId?: string | null) => ['agents', 'workflows', 'runs', workflowId ?? 'all'] as const,
  workflowRunDetail: (runId: string) => ['agents', 'workflows', 'runs', 'detail', runId] as const,
  usage: (days: number, scope: 'mine' | 'all') => ['agents', 'usage', days, scope] as const,
  alertDiagnoses: (alertId: string) => ['agents', 'alert-diagnoses', alertId] as const,
  knowledgeStatus: ['agents', 'knowledge', 'status'] as const,
  knowledgeCollections: ['agents', 'knowledge', 'collections'] as const,
  knowledgeDocuments: (collectionId: string) =>
    ['agents', 'knowledge', 'collections', collectionId, 'documents'] as const,
  knowledgeChunks: (documentId: string) =>
    ['agents', 'knowledge', 'documents', documentId, 'chunks'] as const,
  memories: (scope?: string | null, category?: string | null, keyword?: string | null) =>
    ['agents', 'memories', scope ?? 'all', category ?? 'all', keyword ?? ''] as const,
  guardrailRules: ['agents', 'guardrails', 'rules'] as const,
  guardrailLogs: (phase?: string | null, verdict?: string | null) =>
    ['agents', 'guardrails', 'logs', phase ?? 'all', verdict ?? 'all'] as const,
};
