export function tryParseToolObject(input: unknown): Record<string, unknown> | null {
  if (input && typeof input === 'object' && !Array.isArray(input)) {
    return input as Record<string, unknown>;
  }
  if (typeof input === 'string') {
    const trimmed = input.trim();
    if (trimmed.startsWith('{') && trimmed.endsWith('}')) {
      try {
        const parsed = JSON.parse(trimmed) as unknown;
        if (parsed && typeof parsed === 'object' && !Array.isArray(parsed)) {
          return parsed as Record<string, unknown>;
        }
      } catch {
        return null;
      }
    }
  }
  return null;
}

export const STANDALONE_TOOL_NAMES = new Set<string>([
  'get_operational_overview',
  'get_log_health_summary',
  'list_alerts',
  'get_alert_detail',
  'search_knowledge',
  'search_knowledge_base',
  'save_memory',
  'forget_memory',
]);

export function isKnowledgeSearchToolName(toolName: string): boolean {
  const lower = toolName.toLowerCase();
  return lower === 'search_knowledge' || lower === 'search_knowledge_base';
}

export function hasStructuredToolPayload(
  toolName: string,
  argsText?: string,
  result?: unknown,
  isError?: boolean,
): boolean {
  const lower = toolName.toLowerCase();
  if (!STANDALONE_TOOL_NAMES.has(lower)) return false;
  if (isError) return true;
  if (lower === 'save_memory' || lower === 'forget_memory') {
    return Boolean(tryParseToolObject(result) || tryParseToolObject(argsText));
  }
  const resultObj = tryParseToolObject(result);
  if (!resultObj) return false;
  if (isKnowledgeSearchToolName(lower)) {
    const raw = Array.isArray(resultObj.items)
      ? resultObj.items
      : Array.isArray(resultObj.hits)
        ? resultObj.hits
        : Array.isArray(resultObj.results)
          ? resultObj.results
          : [];
    return raw.length > 0;
  }
  return true;
}
