import type { components } from '@openapi-schema';

type Schemas = components['schemas'];

export type SetupStatusDto = Schemas['SetupStatusDto'];
export type SetupOptionalModuleDto = Schemas['SetupOptionalModuleDto'];
export type SetupPreflightDto = Schemas['SetupPreflightDto'];
export type CompleteSetupInput = Schemas['CompleteSetupRequest'];
export type CompleteSetupResultDto = Schemas['CompleteSetupResultDto'];
