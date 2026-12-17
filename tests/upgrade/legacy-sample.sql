-- Run only against the isolated, seeded database from 89c32d6.
DO $$
BEGIN
    IF (SELECT count(*) FROM "__EFMigrationsHistory") <> 10
       OR NOT EXISTS (SELECT FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261215082447_AddSoftDeleteSupport')
       OR EXISTS (SELECT FROM information_schema.tables WHERE table_schema = current_schema() AND table_name = 'user_preferences')
    THEN
        RAISE EXCEPTION 'Expected the ten published migrations before the personal center';
    END IF;
END $$;

INSERT INTO assets ("Id", "AssetCode", "Name", "Category", "DepartmentId", "OwnerUserId", "IsActive", "RowVersion", "CreatedAtUtc", "UpdatedAtUtc")
SELECT gen_random_uuid(), 'LEGACY-001', 'Sample', 'Test', "DepartmentId", "Id", true, gen_random_uuid(), now(), now()
FROM users WHERE "UserName" = 'emp.a';

INSERT INTO jobs ("Id", "JobType", "OwnerId", "Status", "Progress", "Attempts", "MaxAttempts", "DeduplicationKey", "CreatedAtUtc", "UpdatedAtUtc", "RowVersion")
SELECT gen_random_uuid(), kind, u."Id", 2, 100, 1, 3, batch, now() - interval '61 days', now() - interval '60 days', gen_random_uuid()
FROM users u CROSS JOIN (VALUES ('ExpenseExport', NULL), ('ExpenseImport', 'legacy-batch')) AS j(kind, batch)
WHERE u."UserName" = 'emp.a';

INSERT INTO menus ("Id", "Type", "Code", "Title", "Path", "SortOrder", "IsVisible", "IsActive", "IsPublic", "IsSystemProtected", "RowVersion", "CreatedAtUtc", "UpdatedAtUtc")
VALUES (gen_random_uuid(), 1, 'menu.legacy', 'Legacy portal', '/legacy/portal', 99, true, true, false, false, gen_random_uuid(), now(), now());

INSERT INTO role_menus ("Id", "RoleId", "MenuItemId")
SELECT gen_random_uuid(), r."Id", m."Id" FROM roles r, menus m WHERE r."Name" = 'Employee' AND m."Code" = 'menu.legacy';

-- Except for new resources every original row must still match after both CLI runs.
CREATE VIEW upgrade_rows AS
SELECT 'expenses' AS kind, to_jsonb(e) AS data FROM expense_requests e
UNION ALL SELECT 'assets', to_jsonb(a) FROM assets a
UNION ALL SELECT 'jobs', to_jsonb(j) - 'PayloadVersion' - 'ScheduleRunId' FROM jobs j
UNION ALL SELECT 'menus', to_jsonb(m) FROM menus m
UNION ALL SELECT 'role_menus', to_jsonb(b) FROM role_menus b
UNION ALL SELECT 'role_permission_scopes', to_jsonb(g) FROM role_permission_scopes g
UNION ALL SELECT 'user_roles', to_jsonb(u) FROM user_roles u
UNION ALL SELECT 'history', to_jsonb(h) FROM "__EFMigrationsHistory" h;

CREATE TABLE upgrade_reference AS TABLE upgrade_rows;
