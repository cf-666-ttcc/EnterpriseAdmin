import React, { memo, useEffect, useId, useState } from 'react';
import { useAuiState } from '@assistant-ui/react';
import type { SyntaxHighlighterProps } from '@assistant-ui/react-markdown';
import { Modal } from 'antd';
import { CheckOutlined, CopyOutlined, ExpandOutlined } from '@ant-design/icons';
import { useI18n } from '@/shared/i18n';

function isDarkThemeActive(): boolean {
  if (typeof document === 'undefined') return false;
  return document.documentElement.getAttribute('data-nav-theme') === 'realDark';
}

const AgentMermaidBlockImpl: React.FC<SyntaxHighlighterProps> = ({ code }) => {
  const { t } = useI18n();
  const isPartRunning = useAuiState((s) => s.part.status.type === 'running');
  const rawId = useId();
  const safeId = `aui-mermaid-${rawId.replace(/[^a-zA-Z0-9_-]/g, '')}`;
  const [svg, setSvg] = useState<string | null>(null);
  const [renderFailed, setRenderFailed] = useState(false);
  const [zoomOpen, setZoomOpen] = useState(false);
  const [copied, setCopied] = useState(false);
  const [isDark, setIsDark] = useState<boolean>(isDarkThemeActive);

  useEffect(() => {
    if (typeof document === 'undefined' || typeof MutationObserver === 'undefined') return undefined;
    const observer = new MutationObserver(() => {
      setIsDark(isDarkThemeActive());
    });
    observer.observe(document.documentElement, {
      attributes: true,
      attributeFilter: ['data-nav-theme'],
    });
    return () => observer.disconnect();
  }, []);

  useEffect(() => {
    if (isPartRunning || !code.trim()) {
      return undefined;
    }

    let cancelled = false;
    const timer = window.setTimeout(() => {
      void (async () => {
        try {
          const mermaidModule = await import('mermaid');
          const mermaid = mermaidModule.default;
          mermaid.initialize({
            startOnLoad: false,
            securityLevel: 'strict',
            theme: isDark ? 'dark' : 'default',
            fontFamily: 'inherit',
          });
          const rendered = await mermaid.render(`${safeId}-${Date.now()}`, code.trim());
          if (!cancelled) {
            setSvg(rendered.svg);
            setRenderFailed(false);
          }
        } catch {
          if (!cancelled) {
            setSvg(null);
            setRenderFailed(true);
          }
        }
      })();
    }, 120);

    return () => {
      cancelled = true;
      window.clearTimeout(timer);
    };
  }, [code, isDark, isPartRunning, safeId]);

  const handleCopy = async () => {
    if (!code || !navigator.clipboard) return;
    await navigator.clipboard.writeText(code);
    setCopied(true);
    window.setTimeout(() => setCopied(false), 1800);
  };

  if (isPartRunning) {
    return (
      <div className="aui-mermaid-box is-streaming" data-testid="agent-mermaid-streaming">
        <div className="aui-mermaid-caption">{t('agents.mermaidStreamingPlaceholder')}</div>
        <pre className="aui-shiki-pre">
          <code>{code}</code>
        </pre>
      </div>
    );
  }

  return (
    <div className="aui-mermaid-box" data-testid="agent-mermaid-block">
      <div className="aui-mermaid-toolbar" data-aui-quote-selectable="false">
        <button
          type="button"
          className="agent-wb-action-btn"
          onClick={() => {
            void handleCopy();
          }}
        >
          {copied ? <CheckOutlined /> : <CopyOutlined />}
          <span>{copied ? t('agents.actionCopied') : t('agents.mermaidCopySource')}</span>
        </button>
        {svg && (
          <button
            type="button"
            className="agent-wb-action-btn"
            data-testid="agent-mermaid-zoom-btn"
            onClick={() => setZoomOpen(true)}
          >
            <ExpandOutlined />
            <span>{t('agents.mermaidZoomAction')}</span>
          </button>
        )}
      </div>

      {svg ? (
        <div
          className="aui-mermaid-svg"
          // Mermaid runs with securityLevel: 'strict' (sanitized SVG output)
          dangerouslySetInnerHTML={{ __html: svg }}
        />
      ) : (
        <div className="aui-mermaid-fallback">
          {renderFailed && (
            <div className="aui-mermaid-error">{t('agents.mermaidRenderError')}</div>
          )}
          <pre className="aui-shiki-pre">
            <code>{code}</code>
          </pre>
        </div>
      )}

      <Modal
        open={zoomOpen}
        onCancel={() => setZoomOpen(false)}
        footer={null}
        width="88vw"
        centered
        title={t('agents.mermaidModalTitle')}
      >
        {svg && (
          <div
            className="aui-mermaid-svg is-modal"
            dangerouslySetInnerHTML={{ __html: svg }}
          />
        )}
      </Modal>
    </div>
  );
};

export const AgentMermaidBlock = memo(AgentMermaidBlockImpl);
