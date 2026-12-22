import React, { isValidElement, memo, useMemo, useState } from 'react';
import { CheckOutlined, CopyOutlined } from '@ant-design/icons';
import ReactMarkdown from 'react-markdown';
import remarkGfm from 'remark-gfm';
import { useI18n } from '@/shared/i18n';
import '../styles/workbench.css';

export interface AgentMarkdownViewerProps {
  content: string;
  className?: string;
}

function extractTextFromNode(node: React.ReactNode): string {
  if (typeof node === 'string' || typeof node === 'number') {
    return String(node);
  }
  if (Array.isArray(node)) {
    return node.map(extractTextFromNode).join('');
  }
  if (isValidElement<{ children?: React.ReactNode }>(node)) {
    return extractTextFromNode(node.props.children);
  }
  return '';
}

const StandaloneCodeBlock: React.FC<{ children?: React.ReactNode }> = ({ children }) => {
  const { t } = useI18n();
  const [copied, setCopied] = useState(false);

  const { language, rawCode } = useMemo(() => {
    let lang = '';
    if (isValidElement<{ className?: string; children?: React.ReactNode }>(children)) {
      const cls = children.props.className ?? '';
      const match = /language-([\w-]+)/.exec(cls);
      if (match?.[1]) {
        lang = match[1];
      }
    }
    const text = extractTextFromNode(children).replace(/\n$/, '');
    return { language: lang, rawCode: text };
  }, [children]);

  const handleCopy = async () => {
    if (!rawCode || !navigator.clipboard) return;
    try {
      await navigator.clipboard.writeText(rawCode);
      setCopied(true);
      window.setTimeout(() => setCopied(false), 2000);
    } catch {
      // Ignore clipboard permission errors in restricted environments
    }
  };

  return (
    <div className="agent-wb-code-block">
      <div className="agent-wb-code-header">
        <span>{language || t('agents.codeBlockFallbackLang')}</span>
        <button
          type="button"
          className="agent-wb-action-btn"
          onClick={() => {
            void handleCopy();
          }}
        >
          {copied ? <CheckOutlined /> : <CopyOutlined />}
          <span>{copied ? t('agents.actionCopied') : t('agents.actionCopy')}</span>
        </button>
      </div>
      <pre>{children}</pre>
    </div>
  );
};

const AgentMarkdownViewerImpl: React.FC<AgentMarkdownViewerProps> = ({ content, className }) => {
  const components = useMemo(
    () => ({
      a: ({ children, href, ...props }: React.AnchorHTMLAttributes<HTMLAnchorElement>) => (
        <a {...props} href={href} target="_blank" rel="noreferrer">
          {children}
        </a>
      ),
      table: ({ children, ...props }: React.TableHTMLAttributes<HTMLTableElement>) => (
        <div className="agent-wb-table-wrap">
          <table {...props}>{children}</table>
        </div>
      ),
      pre: ({ children }: React.HTMLAttributes<HTMLPreElement>) => (
        <StandaloneCodeBlock>{children}</StandaloneCodeBlock>
      ),
    }),
    [],
  );

  return (
    <div className={className ? `agent-wb-markdown ${className}` : 'agent-wb-markdown'}>
      <ReactMarkdown remarkPlugins={[remarkGfm]} components={components}>
        {content}
      </ReactMarkdown>
    </div>
  );
};

export const AgentMarkdownViewer = memo(AgentMarkdownViewerImpl);
