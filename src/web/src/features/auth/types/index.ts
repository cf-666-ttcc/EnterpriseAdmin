import type { components } from '@openapi-schema';

type Schemas = components['schemas'];

export type LoginInput = Schemas['LoginRequest'];
export type ChangePasswordInput = Schemas['ChangePasswordRequest'];
