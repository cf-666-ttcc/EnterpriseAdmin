export interface AuditEventDto {
  id: string;
  actorId?: string | null;
  actorName?: string | null;
  action: string;
  resourceType: string;
  resourceId?: string | null;
  outcome: string;
  traceId?: string | null;
  createdAtUtc: string;
  metadataJson?: string | null;
}

export interface AuditEventListParams {
  page?: number;
  pageSize?: number;
  action?: string;
  traceId?: string;
  fromUtc?: string;
  toUtc?: string;
}
