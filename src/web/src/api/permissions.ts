import { openapiClient, unwrapOpenApi } from './openapiClient';
import type { RoleDto } from './types';

/** Read-only role lookup shared by role administration and user administration. */
export function listRoles(signal?: AbortSignal) {
  return unwrapOpenApi<RoleDto[]>(openapiClient.GET('/api/v1/roles', { signal }), 'GET');
}
