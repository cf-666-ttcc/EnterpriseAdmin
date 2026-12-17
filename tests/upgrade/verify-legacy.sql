DO $$
BEGIN
    IF (SELECT count(*) FROM "__EFMigrationsHistory") <> 15
       OR NOT EXISTS (SELECT FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261215110852_AddPersonalCenterAndFileLinks')
       OR NOT EXISTS (SELECT FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261215153359_AddPositionsAndFileLifecycle')
       OR NOT EXISTS (SELECT FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261216022946_PositionTransfers')
       OR NOT EXISTS (SELECT FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261216024735_Announcements')
       OR NOT EXISTS (SELECT FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261216202200_S3PlatformCapabilities')
       OR NOT EXISTS (SELECT FROM information_schema.tables WHERE table_schema = current_schema() AND table_name = 'positions')
       OR NOT EXISTS (SELECT FROM information_schema.tables WHERE table_schema = current_schema() AND table_name = 'user_assignment_history')
       OR NOT EXISTS (SELECT FROM information_schema.tables WHERE table_schema = current_schema() AND table_name = 'job_schedules')
       OR NOT EXISTS (SELECT FROM information_schema.tables WHERE table_schema = current_schema() AND table_name = 'schedule_runs')
       OR NOT EXISTS (SELECT FROM information_schema.tables WHERE table_schema = current_schema() AND table_name = 'setting_revisions')
       OR NOT EXISTS (SELECT FROM information_schema.tables WHERE table_schema = current_schema() AND table_name = 'module_states')
       OR NOT EXISTS (SELECT FROM menus WHERE "Path" = '/profile')
       OR NOT EXISTS (SELECT FROM menus WHERE "Path" = '/organization/positions')
       OR NOT EXISTS (SELECT FROM menus WHERE "Path" = '/files')
       OR NOT EXISTS (SELECT FROM menus WHERE "Path" = '/operations/schedules')
       OR NOT EXISTS (SELECT FROM menus WHERE "Path" = '/system/modules')
       OR NOT EXISTS (SELECT FROM assets WHERE "AssetCode" = 'LEGACY-001')
       OR NOT EXISTS (SELECT FROM expense_requests)
       OR (SELECT count(*) FROM jobs) <> 2
       OR NOT EXISTS (SELECT FROM menus m JOIN role_menus b ON b."MenuItemId" = m."Id" WHERE m."Code" = 'menu.legacy')
    THEN
        RAISE EXCEPTION 'Unexpected migration history, menus or legacy sample';
    END IF;

    IF EXISTS (TABLE upgrade_reference EXCEPT ALL TABLE upgrade_rows) THEN
        RAISE EXCEPTION 'Lost or changed legacy rows';
    END IF;
END $$;

SELECT kind, count(*) AS preserved FROM upgrade_reference GROUP BY kind ORDER BY kind;
