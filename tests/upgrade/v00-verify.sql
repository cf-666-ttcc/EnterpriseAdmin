-- Post-S3 upgrade V00 verification query: asserts zero lost S2 IDs, intact counts, custom role isolation,
-- custom menu preservation, settings preservation, and presence of S3 tables & menus.
BEGIN;
DO $$
DECLARE
    v_missing_count bigint;
    v_missing_sample text;
    v_custom_grants bigint;
    v_custom_menus text[];
    v_pos_title text;
    v_pos_sort int;
    v_site_name text;
    v_export_days text;
    v_has_full boolean;
BEGIN
    SELECT EXISTS (
        SELECT 1 FROM information_schema.tables
        WHERE table_schema = 'public' AND table_name = 'expense_requests'
    ) INTO v_has_full;

    -- 1. Build live ID set for all snapshotted S2 tables
    CREATE TEMP TABLE v00_live_ids (table_name text NOT NULL, row_id text NOT NULL) ON COMMIT DROP;

    INSERT INTO v00_live_ids (table_name, row_id)
    SELECT 'roles', "Id"::text FROM roles
    UNION ALL SELECT 'users', "Id"::text FROM users
    UNION ALL SELECT 'departments', "Id"::text FROM departments
    UNION ALL SELECT 'user_roles', "UserId"::text || ':' || "RoleId"::text FROM user_roles
    UNION ALL SELECT 'role_permission_scopes', "Id"::text FROM role_permission_scopes
    UNION ALL SELECT 'menus', "Id"::text FROM menus
    UNION ALL SELECT 'role_menus', "Id"::text FROM role_menus
    UNION ALL SELECT 'user_preferences', "Id"::text FROM user_preferences
    UNION ALL SELECT 'positions', "Id"::text FROM positions
    UNION ALL SELECT 'user_assignment_history', "Id"::text FROM user_assignment_history
    UNION ALL SELECT 'announcements', "Id"::text FROM announcements
    UNION ALL SELECT 'announcement_recipients', "AnnouncementId"::text || ':' || "Version"::text || ':' || "Channel" || ':' || "UserId"::text FROM announcement_recipients
    UNION ALL SELECT 'files', "Id"::text FROM files
    UNION ALL SELECT 'file_links', "Id"::text FROM file_links
    UNION ALL SELECT 'notifications', "Id"::text FROM notifications
    UNION ALL SELECT 'system_settings', "Key" FROM system_settings
    UNION ALL SELECT 'dictionary_types', "Id"::text FROM dictionary_types
    UNION ALL SELECT 'dictionary_items', "Id"::text FROM dictionary_items
    UNION ALL SELECT 'jobs', "Id"::text FROM jobs
    UNION ALL SELECT 'audit_events', "Id"::text FROM audit_events
    UNION ALL SELECT 'migrations', "MigrationId" FROM "__EFMigrationsHistory";

    IF v_has_full THEN
        INSERT INTO v00_live_ids (table_name, row_id)
        SELECT 'assets', "Id"::text FROM assets
        UNION ALL SELECT 'expense_requests', "Id"::text FROM expense_requests;
    END IF;

    -- Check zero lost S2 IDs
    SELECT count(*), string_agg(table_name || ':' || row_id, ', ') FILTER (WHERE seq <= 10)
    INTO v_missing_count, v_missing_sample
    FROM (
        SELECT *, row_number() OVER (ORDER BY table_name, row_id) AS seq
        FROM (
            SELECT table_name, row_id FROM v00_s2_snapshot_ids
            EXCEPT
            SELECT table_name, row_id FROM v00_live_ids
        ) missing
    ) numbered;

    IF v_missing_count > 0 THEN
        RAISE EXCEPTION 'V00 FAILED: Lost % S2 rows after upgrade! Sample: %', v_missing_count, v_missing_sample;
    END IF;

    -- 2. CustomS2Role must gain ZERO permission scopes and keep ONLY menu.s2_custom
    SELECT count(*) INTO v_custom_grants
    FROM role_permission_scopes rps
    JOIN roles r ON r."Id" = rps."RoleId"
    WHERE r."Name" = 'CustomS2Role';

    SELECT array_agg(m."Code"::text) INTO v_custom_menus
    FROM role_menus rm
    JOIN roles r ON r."Id" = rm."RoleId"
    JOIN menus m ON m."Id" = rm."MenuItemId"
    WHERE r."Name" = 'CustomS2Role';

    IF v_custom_grants <> 0 OR v_custom_menus IS DISTINCT FROM ARRAY['menu.s2_custom'] THEN
        RAISE EXCEPTION 'V00 FAILED: CustomS2Role authorization mutated! grants=% (expected 0), menus=% (expected menu.s2_custom)', v_custom_grants, v_custom_menus;
    END IF;

    -- 3. Admin-edited system menu title & sortOrder preserved
    SELECT "Title", "SortOrder" INTO v_pos_title, v_pos_sort
    FROM menus WHERE "Code" = 'menu.positions';

    IF v_pos_title IS DISTINCT FROM 'S2自定义岗位标题' OR v_pos_sort IS DISTINCT FROM 77 THEN
        RAISE EXCEPTION 'V00 FAILED: Admin-customized menu.positions overwritten! title=%, sortOrder=%', v_pos_title, v_pos_sort;
    END IF;

    -- 4. Existing system_settings overrides preserved
    SELECT "Value" INTO v_site_name FROM system_settings WHERE "Key" = 'SiteName';
    SELECT "Value" INTO v_export_days FROM system_settings WHERE "Key" = 'ExportRetentionDays';
    IF v_site_name IS DISTINCT FROM 'S2遗留站点' OR v_export_days IS DISTINCT FROM '9' THEN
        RAISE EXCEPTION 'V00 FAILED: S2 system_settings overwritten! SiteName=%, ExportRetentionDays=%', v_site_name, v_export_days;
    END IF;

    -- 5. Expected S3 tables & menus exist
    IF NOT EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'public' AND table_name = 'job_schedules')
       OR NOT EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'public' AND table_name = 'schedule_runs')
       OR NOT EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'public' AND table_name = 'setting_revisions')
       OR NOT EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'public' AND table_name = 'module_states')
    THEN
        RAISE EXCEPTION 'V00 FAILED: Missing one or more S3 tables (job_schedules, schedule_runs, setting_revisions, module_states)';
    END IF;

    IF NOT EXISTS (SELECT 1 FROM menus WHERE "Path" = '/operations/schedules')
       OR NOT EXISTS (SELECT 1 FROM menus WHERE "Path" = '/system/modules')
    THEN
        RAISE EXCEPTION 'V00 FAILED: Missing S3 menus (/operations/schedules or /system/modules) after --init-menus';
    END IF;
END $$;

-- Print before vs after table counts for traceability
SELECT s.table_name, s.row_count AS s2_before, count(l.row_id) AS s3_after, count(l.row_id) - s.row_count AS delta
FROM v00_s2_snapshot_counts s
LEFT JOIN v00_live_ids l ON l.table_name = s.table_name
GROUP BY s.table_name, s.row_count
ORDER BY s.table_name;
COMMIT;
