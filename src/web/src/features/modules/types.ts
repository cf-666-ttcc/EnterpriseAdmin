export type ModuleRuntimeStatus =
  | 'Enabled'
  | 'Draining'
  | 'Disabled'
  | 'PendingRestart'
  | 'ConfigError';

export type ModuleDesiredStatus = 'Enabled' | 'Disabled';

export interface ModuleStatusDto {
  key: string;
  name: string;
  version: string;
  description?: string | null;
  isRequired: boolean;
  requiresRestart: boolean;
  status: ModuleRuntimeStatus;
  desiredStatus: ModuleDesiredStatus;
  dependencies: string[];
  dependents: string[];
  inFlightJobCount: number;
  activeScheduleCount: number;
  configHealthy: boolean;
  diagnostics: string[];
  affectedMenus: string[];
  affectedJobTypes: string[];
  affectedCards: string[];
  reason?: string | null;
  updatedByName?: string | null;
  updatedAtUtc?: string | null;
  rowVersion: string | null;
}

export interface PreviewModuleStateInput {
  targetState: ModuleDesiredStatus;
}

export interface ModuleStateChangePreviewDto {
  moduleKey: string;
  currentState: ModuleRuntimeStatus;
  targetState: ModuleDesiredStatus;
  canExecute: boolean;
  blockers: string[];
  warnings: string[];
  inFlightJobCount: number;
  activeScheduleCount: number;
  willDrain: boolean;
  willRequireRestart: boolean;
  affectedMenus: string[];
  affectedPermissions: string[];
  affectedJobTypes: string[];
  affectedCards: string[];
  rowVersion: string | null;
}

export interface UpdateModuleStateInput {
  targetState: ModuleDesiredStatus;
  rowVersion: string | null;
  reason: string;
}
