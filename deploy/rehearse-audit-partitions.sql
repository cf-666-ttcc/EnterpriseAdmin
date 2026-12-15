-- psql -v ON_ERROR_STOP=1 -f deploy/rehearse-audit-partitions.sql
-- Offline rehearsal only. No cutover or archive deletion. Always rolls back.
BEGIN;
SET LOCAL TIME ZONE 'UTC';
LOCK TABLE audit_events IN SHARE MODE;
CREATE TABLE audit_events_monthly (LIKE audit_events INCLUDING DEFAULTS INCLUDING CONSTRAINTS,
    PRIMARY KEY ("CreatedAtUtc", "Id")) PARTITION BY RANGE ("CreatedAtUtc");
DO $$
DECLARE
    first_month date;
    end_month date;
BEGIN
    SELECT date_trunc('month', least(min("CreatedAtUtc"), now()))::date,
           date_trunc('month', greatest(max("CreatedAtUtc"), now()))::date + interval '2 months'
      INTO first_month, end_month FROM audit_events;
    WHILE first_month < end_month LOOP
        EXECUTE format('CREATE TABLE %I PARTITION OF audit_events_monthly FOR VALUES FROM (%L) TO (%L)',
            'audit_events_' || to_char(first_month, 'YYYYMM'), first_month, first_month + interval '1 month');
        first_month := first_month + interval '1 month';
    END LOOP;
    INSERT INTO audit_events_monthly SELECT * FROM audit_events;
    IF (SELECT count(*) FROM audit_events_monthly) <> (SELECT count(*) FROM audit_events) THEN
        RAISE EXCEPTION 'Audit event count mismatch';
    END IF;
END $$;
CREATE INDEX ON audit_events_monthly ("TraceId");
CREATE INDEX ON audit_events_monthly ("ActorId");
CREATE INDEX ON audit_events_monthly ("ResourceType", "ResourceId");
CREATE INDEX ON audit_events_monthly USING gin ("Action" public.gin_trgm_ops);
SELECT tableoid::regclass, count(*) FROM audit_events_monthly GROUP BY tableoid ORDER BY 1;
ROLLBACK;
