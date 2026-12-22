---
name: ops-troubleshooter
description: Standard operating procedures for diagnosing EnterpriseAdmin runtime health, alerts, audit traces, background jobs, and cache status. Load when diagnosing incidents, latency spikes, errors, or operational alerts.
---

# EnterpriseAdmin Operational Troubleshooting SOP

1. **Start with live overview**: Before forming hypotheses, call `get_operational_overview` (if caller has `monitoring.read`) to inspect Database, FileStorage, API 5xx/P95, BackgroundProcessing (Hangfire), and active alert counts.
2. **Respect telemetry semantics strictly**:
   - `NotCollected` means the sampler has not yet produced a valid sample (cold start). Do NOT report it as a confirmed outage.
   - `NoTraffic` / `IsLowTraffic = true` means request volume is below minimum sample threshold.
   - `IsStale = true` means the latest probe failed or expired and the displayed values are retained from `LastSuccessAtUtc`; call this out explicitly.
   - HTTP 4xx (`ClientErrorCount`, `AuthDeniedCount`) are diagnostic signals and do NOT automatically indicate 5xx server availability failure.
3. **Correlate across F12 -> F11 -> Jobs -> Cache**:
   - For any active or acknowledged alert, call `get_alert_detail` and inspect `AuditCorrelation` (`AuditRefType` / `AuditRefId` / `TraceId`).
   - If the caller holds `audit.read`, call `lookup_audit_trace` or `search_audit_events` using the alert's `TraceId` or `AuditRefId` to trace root causes and related actions.
   - For queue backlogs or failed jobs, call `list_recent_jobs` and `list_recurring_tasks` and distinguish `ExecutableNowCount` vs `WaitingRetryBackoffCount`.
   - For cache hit-ratio degradation or stale permissions/settings, call `get_cache_overview` (and `preview_cache_region` only for non-sensitive public regions).
4. **Safe remediation**:
   - Never mutate state silently. Only invoke `acknowledge_alert` when the user explicitly asks to acknowledge an alert, and summarize the alert ID, rule name, current status, and confirmation note clearly before requesting approval.
   - Never claim an alert is resolved after acknowledging it; acknowledging only marks operator awareness while the underlying metric condition remains evaluated by the sampler.
5. **Output format**:
   - Structure your response as: **现状摘要（Facts）** -> **关联证据（Evidence）** -> **可能原因（Hypotheses）** -> **建议排查/处置步骤（Next Steps）**.
