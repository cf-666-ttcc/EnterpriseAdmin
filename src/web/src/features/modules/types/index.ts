import type { components } from '@openapi-schema';

type Schemas = components['schemas'];

export type ModuleStatusDto = Schemas['ModuleStatusDto'];
export type ModuleRuntimeStatus = ModuleStatusDto['status'];
export type ModuleDesiredStatus = ModuleStatusDto['desiredStatus'];

export type PreviewModuleStateInput = Schemas['PreviewModuleStateRequest'];
export type ModuleStateChangePreviewDto = Schemas['ModuleStateChangePreviewDto'];
export type UpdateModuleStateInput = Schemas['UpdateModuleStateRequest'];
