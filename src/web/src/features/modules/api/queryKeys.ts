export const modulesKeys = {
  all: ['modules'] as const,
  agentPolicy: (key: string) => ['modules', key, 'agent-policy'] as const,
};
