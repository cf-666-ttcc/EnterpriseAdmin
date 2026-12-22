import type { AgentMessageDto } from '../types';

export function exportConversationAsMarkdown(
  title: string,
  messages: readonly AgentMessageDto[],
): boolean {
  if (messages.length === 0 || typeof document === 'undefined') {
    return false;
  }

  const lines: string[] = [`# ${title || 'Agent Conversation'}`, ''];
  for (const msg of messages) {
    const roleLabel = msg.role === 'user' ? 'User' : 'Assistant';
    const meta = msg.modelSnapshot ? ` (${msg.modelSnapshot})` : '';
    lines.push(`## ${roleLabel}${meta}`, '', msg.content.trim(), '');
  }

  const markdown = lines.join('\n');
  const blob = new Blob([markdown], { type: 'text/markdown;charset=utf-8' });
  const url = URL.createObjectURL(blob);
  const safeName = (title || 'agent-conversation')
    .replace(/[\\/:*?"<>|]/g, '-')
    .slice(0, 60);

  const anchor = document.createElement('a');
  anchor.href = url;
  anchor.download = `${safeName}.md`;
  document.body.appendChild(anchor);
  anchor.click();
  document.body.removeChild(anchor);
  URL.revokeObjectURL(url);
  return true;
}
