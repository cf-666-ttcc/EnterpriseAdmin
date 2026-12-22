import React, { memo, useEffect, useState } from 'react';
import { useAuiState } from '@assistant-ui/react';
import type { SyntaxHighlighterProps } from '@assistant-ui/react-markdown';
import type { createHighlighterCore } from 'shiki/core';

type ShikiHighlighterInstance = Awaited<ReturnType<typeof createHighlighterCore>>;

let highlighterPromise: Promise<ShikiHighlighterInstance> | null = null;
const loadedLangs = new Set<string>();

const LANG_ALIASES: Record<string, string> = {
  cs: 'csharp',
  'c#': 'csharp',
  csharp: 'csharp',
  ts: 'typescript',
  typescript: 'typescript',
  tsx: 'tsx',
  js: 'javascript',
  javascript: 'javascript',
  jsx: 'jsx',
  json: 'json',
  jsonc: 'json',
  sql: 'sql',
  postgres: 'sql',
  postgresql: 'sql',
  bash: 'bash',
  sh: 'bash',
  shell: 'bash',
  powershell: 'powershell',
  ps1: 'powershell',
  pwsh: 'powershell',
  yaml: 'yaml',
  yml: 'yaml',
  xml: 'xml',
  html: 'html',
  css: 'css',
  md: 'markdown',
  markdown: 'markdown',
  python: 'python',
  py: 'python',
  diff: 'diff',
};

const LANG_LOADERS: Record<string, () => Promise<unknown>> = {
  csharp: () => import('@shikijs/langs/csharp'),
  typescript: () => import('@shikijs/langs/typescript'),
  tsx: () => import('@shikijs/langs/tsx'),
  javascript: () => import('@shikijs/langs/javascript'),
  jsx: () => import('@shikijs/langs/jsx'),
  json: () => import('@shikijs/langs/json'),
  sql: () => import('@shikijs/langs/sql'),
  bash: () => import('@shikijs/langs/bash'),
  powershell: () => import('@shikijs/langs/powershell'),
  yaml: () => import('@shikijs/langs/yaml'),
  xml: () => import('@shikijs/langs/xml'),
  html: () => import('@shikijs/langs/html'),
  css: () => import('@shikijs/langs/css'),
  markdown: () => import('@shikijs/langs/markdown'),
  python: () => import('@shikijs/langs/python'),
  diff: () => import('@shikijs/langs/diff'),
};

async function getShikiHighlighter(): Promise<ShikiHighlighterInstance> {
  if (!highlighterPromise) {
    highlighterPromise = (async () => {
      const [{ createHighlighterCore }, { createJavaScriptRegexEngine }, lightTheme, darkTheme] =
        await Promise.all([
          import('shiki/core'),
          import('shiki/engine/javascript'),
          import('@shikijs/themes/github-light-default'),
          import('@shikijs/themes/github-dark-default'),
        ]);
      return createHighlighterCore({
        themes: [lightTheme.default, darkTheme.default],
        langs: [],
        engine: createJavaScriptRegexEngine(),
      });
    })();
  }
  return highlighterPromise;
}

function isDarkTheme(): boolean {
  if (typeof document === 'undefined') return false;
  return document.documentElement.getAttribute('data-nav-theme') === 'realDark';
}

const AgentSyntaxHighlighterImpl: React.FC<SyntaxHighlighterProps> = ({ language, code }) => {
  const isPartRunning = useAuiState((s) => s.part.status.type === 'running');
  const [highlightedHtml, setHighlightedHtml] = useState<string | null>(null);
  const [isDark, setIsDark] = useState<boolean>(isDarkTheme);
  const normalizedLang = LANG_ALIASES[(language || '').trim().toLowerCase()];

  useEffect(() => {
    if (typeof document === 'undefined' || typeof MutationObserver === 'undefined') return undefined;
    const observer = new MutationObserver(() => {
      setIsDark(isDarkTheme());
    });
    observer.observe(document.documentElement, {
      attributes: true,
      attributeFilter: ['data-nav-theme'],
    });
    return () => observer.disconnect();
  }, []);

  useEffect(() => {
    if (isPartRunning || !normalizedLang || !LANG_LOADERS[normalizedLang] || !code.trim()) {
      return undefined;
    }

    let cancelled = false;
    const timer = window.setTimeout(() => {
      void (async () => {
        try {
          const highlighter = await getShikiHighlighter();
          if (!loadedLangs.has(normalizedLang)) {
            const mod = (await LANG_LOADERS[normalizedLang]!()) as { default: unknown };
            await highlighter.loadLanguage(mod.default as never);
            loadedLangs.add(normalizedLang);
          }
          const html = highlighter.codeToHtml(code.trimEnd(), {
            lang: normalizedLang,
            theme: isDark ? 'github-dark-default' : 'github-light-default',
          });
          if (!cancelled) {
            setHighlightedHtml(html);
          }
        } catch {
          if (!cancelled) {
            setHighlightedHtml(null);
          }
        }
      })();
    }, 150);

    return () => {
      cancelled = true;
      window.clearTimeout(timer);
    };
  }, [code, isDark, isPartRunning, normalizedLang]);

  if (isPartRunning || !highlightedHtml) {
    return (
      <div className={`aui-shiki-base${isPartRunning ? ' aui-shiki-streaming' : ''}`}>
        <pre className="aui-shiki-pre">
          <code>{code.trimEnd()}</code>
        </pre>
      </div>
    );
  }

  return (
    <div
      className="aui-shiki-base"
      data-testid="agent-shiki-highlighted"
      dangerouslySetInnerHTML={{ __html: highlightedHtml }}
    />
  );
};

export const AgentSyntaxHighlighter = memo(AgentSyntaxHighlighterImpl);
