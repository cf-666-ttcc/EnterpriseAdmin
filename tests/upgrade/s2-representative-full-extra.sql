-- Full-edition extra S2 fixtures (assets + snapshot of assets & expense_requests)
BEGIN;

DO $$
DECLARE
    v_emp_a uuid;
    v_dept_a uuid;
    v_now timestamptz := TIMESTAMPTZ '2026-12-16T00:30:00Z';
    v_asset_id uuid := '11111111-1111-4111-8111-000000000060';
BEGIN
    SELECT "Id", "DepartmentId" INTO v_emp_a, v_dept_a FROM users WHERE "UserName" = 'emp.a';
    INSERT INTO assets ("Id", "AssetCode", "Name", "Category", "DepartmentId", "OwnerUserId", "IsActive", "Notes", "RowVersion", "CreatedAtUtc", "UpdatedAtUtc", "IsDeleted")
    VALUES (v_asset_id, 'S2-ASSET-001', 'S2遗留测试设备', 'IT', v_dept_a, v_emp_a, true, 'V00 full upgrade preservation', gen_random_uuid(), v_now, v_now, false);
END $$;

INSERT INTO v00_s2_snapshot_ids (table_name, row_id)
SELECT 'assets', "Id"::text FROM assets
UNION ALL SELECT 'expense_requests', "Id"::text FROM expense_requests;

INSERT INTO v00_s2_snapshot_counts (table_name, row_count)
SELECT table_name, count(*)::bigint
FROM v00_s2_snapshot_ids
WHERE table_name IN ('assets', 'expense_requests')
GROUP BY table_name;

COMMIT;
