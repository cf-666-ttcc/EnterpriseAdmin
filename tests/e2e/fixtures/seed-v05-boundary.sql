-- Run once after development seeding in a fresh, dedicated E2E database.
DO $$
DECLARE
    dept uuid;
BEGIN
    IF current_database() NOT IN ('enterprise_admin_e2e', 'enterprise_admin_framework_e2e') THEN
        RAISE EXCEPTION 'V05 requires an isolated E2E database';
    END IF;
    SELECT "Id" INTO STRICT dept FROM departments WHERE "Code" = 'DEPT-A';
    INSERT INTO positions ("Id", "RowVersion", "Code", "Name", "DepartmentId", "SortOrder", "IsActive", "CreatedAtUtc", "UpdatedAtUtc")
    SELECT gen_random_uuid(), gen_random_uuid(), code, code, dept, idx, true, instant, instant
    FROM (VALUES
        (1, 'V05-SH-BEFORE', TIMESTAMPTZ '2026-12-15 15:59:59Z'),
        (2, 'V05-SH-IN',     TIMESTAMPTZ '2026-12-15 16:00:00Z'),
        (3, 'V05-PIVOT',     TIMESTAMPTZ '2026-12-16 00:30:00Z'),
        (4, 'V05-LA-IN',     TIMESTAMPTZ '2026-12-16 07:59:59Z'),
        (5, 'V05-LA-EXCL',   TIMESTAMPTZ '2026-12-16 08:00:00Z'),
        (6, 'V05-SH-EXCL',   TIMESTAMPTZ '2026-12-16 16:00:00Z')
    ) AS boundary(idx, code, instant);
END $$;
