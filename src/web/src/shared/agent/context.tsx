/* eslint-disable react-refresh/only-export-components */
import React, { createContext, useCallback, useContext, useEffect, useMemo, useState } from 'react';

export interface AgentPageContext {
  moduleKey?: string;
  routePath?: string;
  entityType?: string;
  entityId?: string;
  title?: string;
}

export interface OpenCopilotRequest {
  prompt?: string;
  agentSlug?: string;
  autoSend?: boolean;
  contextOverride?: AgentPageContext;
}

export interface AgentCopilotLiveStatus {
  hasActiveRun: boolean;
  pendingApprovalCount: number;
}

export interface AgentCopilotContextValue {
  open: boolean;
  pageContext: AgentPageContext | null;
  pendingRequest: OpenCopilotRequest | null;
  hasActiveRun: boolean;
  pendingApprovalCount: number;
  openCopilot: (req?: OpenCopilotRequest) => void;
  closeCopilot: () => void;
  toggleCopilot: () => void;
  consumePendingRequest: () => void;
  setRegisteredPageContext: (ctx: AgentPageContext | null) => void;
  setLiveStatus: (status: AgentCopilotLiveStatus) => void;
}

const AgentCopilotContext = createContext<AgentCopilotContextValue | null>(null);

export const AgentCopilotProvider: React.FC<{ children: React.ReactNode }> = ({ children }) => {
  const [open, setOpen] = useState(false);
  const [pageContext, setPageContext] = useState<AgentPageContext | null>(null);
  const [pendingRequest, setPendingRequest] = useState<OpenCopilotRequest | null>(null);
  const [liveStatus, setLiveStatusState] = useState<AgentCopilotLiveStatus>({
    hasActiveRun: false,
    pendingApprovalCount: 0,
  });

  const openCopilot = useCallback((req?: OpenCopilotRequest) => {
    if (req?.contextOverride) {
      setPageContext(req.contextOverride);
    }
    if (req && (req.prompt || req.agentSlug || req.autoSend)) {
      setPendingRequest(req);
    }
    setOpen(true);
  }, []);

  const closeCopilot = useCallback(() => {
    setOpen(false);
  }, []);

  const toggleCopilot = useCallback(() => {
    setOpen((prev) => !prev);
  }, []);

  const consumePendingRequest = useCallback(() => {
    setPendingRequest(null);
  }, []);

  const setLiveStatus = useCallback((next: AgentCopilotLiveStatus) => {
    setLiveStatusState((prev) =>
      prev.hasActiveRun === next.hasActiveRun && prev.pendingApprovalCount === next.pendingApprovalCount
        ? prev
        : next,
    );
  }, []);

  const value = useMemo<AgentCopilotContextValue>(
    () => ({
      open,
      pageContext,
      pendingRequest,
      hasActiveRun: liveStatus.hasActiveRun,
      pendingApprovalCount: liveStatus.pendingApprovalCount,
      openCopilot,
      closeCopilot,
      toggleCopilot,
      consumePendingRequest,
      setRegisteredPageContext: setPageContext,
      setLiveStatus,
    }),
    [
      closeCopilot,
      consumePendingRequest,
      liveStatus.hasActiveRun,
      liveStatus.pendingApprovalCount,
      open,
      openCopilot,
      pageContext,
      pendingRequest,
      setLiveStatus,
      toggleCopilot,
    ],
  );

  return <AgentCopilotContext.Provider value={value}>{children}</AgentCopilotContext.Provider>;
};

export function useAgentCopilot(): AgentCopilotContextValue | null {
  return useContext(AgentCopilotContext);
}

/**
 * Registers the current page or drawer's active business entity with the global AI Copilot
 * without importing anything from `@/features/agents`. Clears automatically on unmount.
 */
export function useRegisterAgentContext(context: AgentPageContext | null): void {
  const copilot = useContext(AgentCopilotContext);
  const setRegisteredPageContext = copilot?.setRegisteredPageContext;
  const moduleKey = context?.moduleKey;
  const routePath = context?.routePath;
  const entityType = context?.entityType;
  const entityId = context?.entityId;
  const title = context?.title;

  useEffect(() => {
    if (!setRegisteredPageContext) return;
    if (!entityType && !entityId && !moduleKey) {
      setRegisteredPageContext(null);
      return;
    }
    setRegisteredPageContext({
      moduleKey,
      routePath,
      entityType,
      entityId,
      title,
    });
    return () => {
      setRegisteredPageContext(null);
    };
  }, [entityId, entityType, moduleKey, routePath, setRegisteredPageContext, title]);
}
