-- Representative S2 (677d5cb) fixture + pre-upgrade V00 snapshot (works for both Full and Framework editions)
BEGIN;

DO $$
DECLARE
    v_emp_a uuid;
    v_sysadmin uuid;
    v_dept_a uuid;
    v_dept_hq uuid;
    v_now timestamptz := TIMESTAMPTZ '2026-12-16T00:30:00Z';
    v_custom_role uuid := '11111111-1111-4111-8111-000000000001';
    v_custom_menu uuid := '11111111-1111-4111-8111-000000000002';
    v_custom_rm   uuid := '11111111-1111-4111-8111-000000000003';
    v_pos_id      uuid := '11111111-1111-4111-8111-000000000010';
    v_hist_id     uuid := '11111111-1111-4111-8111-000000000011';
    v_file_id     uuid := '11111111-1111-4111-8111-000000000020';
    v_ann_pub_id  uuid := '11111111-1111-4111-8111-000000000021';
    v_ann_pub_ver uuid := '11111111-1111-4111-8111-000000000029';
    v_link_id     uuid := '11111111-1111-4111-8111-000000000022';
    v_notif_id    uuid := '11111111-1111-4111-8111-000000000023';
    v_ann_dft_id  uuid := '11111111-1111-4111-8111-000000000024';
    v_ann_dft_ver uuid := '11111111-1111-4111-8111-000000000025';
    v_dict_type   uuid := '11111111-1111-4111-8111-000000000030';
    v_dict_act    uuid := '11111111-1111-4111-8111-000000000031';
    v_dict_inact  uuid := '11111111-1111-4111-8111-000000000032';
    v_job_ok      uuid := '11111111-1111-4111-8111-000000000040';
    v_job_fail    uuid := '11111111-1111-4111-8111-000000000041';
    v_audit_id    uuid := '11111111-1111-4111-8111-000000000050';
    v_pref_app    uuid := '11111111-1111-4111-8111-000000000070';
    v_pref_loc    uuid := '11111111-1111-4111-8111-000000000071';
BEGIN
    SELECT "Id", "DepartmentId" INTO v_emp_a, v_dept_a FROM users WHERE "UserName" = 'emp.a';
    SELECT "Id", "DepartmentId" INTO v_sysadmin, v_dept_hq FROM users WHERE "UserName" = 'sysadmin';
    IF v_emp_a IS NULL OR v_sysadmin IS NULL OR v_dept_a IS NULL THEN
        RAISE EXCEPTION 'Expected seeded S2 users emp.a and sysadmin';
    END IF;

    -- 1. Custom S2 role + custom menu + binding (must NOT gain automatic S3 grants)
    INSERT INTO roles ("Id", "Name", "NormalizedName", "Description", "IsSystemProtected", "RowVersion", "ConcurrencyStamp", "CreatedAtUtc", "UpdatedAtUtc")
    VALUES (v_custom_role, 'CustomS2Role', 'CUSTOMS2ROLE', 'S2 custom role for V00 upgrade verification', false, gen_random_uuid(), gen_random_uuid()::text, v_now, v_now);

    INSERT INTO menus ("Id", "Type", "Code", "Title", "Path", "SortOrder", "IsVisible", "IsActive", "IsPublic", "IsSystemProtected", "RowVersion", "CreatedAtUtc", "UpdatedAtUtc")
    VALUES (v_custom_menu, 1, 'menu.s2_custom', 'S2自定义门户', '/s2/custom', 98, true, true, false, false, gen_random_uuid(), v_now, v_now);

    INSERT INTO role_menus ("Id", "RoleId", "MenuItemId")
    VALUES (v_custom_rm, v_custom_role, v_custom_menu);

    -- Admin-customized existing system menu (title & sortOrder must survive S3 --init-menus)
    UPDATE menus
    SET "Title" = 'S2自定义岗位标题', "SortOrder" = 77, "RowVersion" = gen_random_uuid(), "UpdatedAtUtc" = v_now
    WHERE "Code" = 'menu.positions';

    -- 2. User preferences (F01)
    INSERT INTO user_preferences ("Id", "UserId", "Group", "SchemaVersion", "ValuesJson", "RowVersion", "CreatedAtUtc", "UpdatedAtUtc")
    VALUES
      (v_pref_app, v_emp_a, 'appearance', 1, '{"navTheme":"realDark","layout":"side"}', gen_random_uuid(), v_now, v_now),
      (v_pref_loc, v_emp_a, 'locale', 1, '{"timezone":"America/New_York","dateFormat":"YYYY/MM/DD"}', gen_random_uuid(), v_now, v_now);

    -- 3. Position & assignment history (F02)
    INSERT INTO positions ("Id", "RowVersion", "Code", "Name", "Description", "DepartmentId", "SortOrder", "IsActive", "CreatedAtUtc", "UpdatedAtUtc")
    VALUES (v_pos_id, gen_random_uuid(), 'S2-POS-001', 'S2遗留研发岗', 'S2 upgrade baseline position', v_dept_a, 10, true, v_now, v_now);

    UPDATE users SET "PositionId" = v_pos_id WHERE "Id" = v_emp_a;

    INSERT INTO user_assignment_history (
        "Id", "UserId", "FromDepartmentId", "FromDepartmentName", "ToDepartmentId", "ToDepartmentName",
        "FromPositionId", "FromPositionName", "ToPositionId", "ToPositionName",
        "Reason", "OperatorId", "OperatorName", "CreatedAtUtc"
    )
    VALUES (
        v_hist_id, v_emp_a, v_dept_a, '研发部（A部门）', v_dept_a, '研发部（A部门）',
        NULL, NULL, v_pos_id, 'S2遗留研发岗',
        'S2 initial assignment', v_sysadmin, '系统管理员', v_now
    );

    -- 4. Announcements, recipients, files, file_links, notifications (F03 + F04)
    INSERT INTO files ("Id", "StorageKey", "OriginalFileName", "ContentType", "SizeBytes", "OwnerId", "RelatedResourceType", "RelatedResourceId", "Status", "CreatedAtUtc", "Purpose")
    VALUES (v_file_id, 's2-legacy-note.txt', 's2-legacy-note.txt', 'text/plain', 18, v_sysadmin, 'Announcement', v_ann_pub_id::text, 'Active', v_now, 'announcement');

    INSERT INTO announcements ("Id", "Version", "AuthorId", "DepartmentId", "Title", "Body", "Summary", "AudienceJson", "Files", "RequireAcknowledgement", "CreatedAtUtc", "PublishedAtUtc", "JobId", "PublisherId")
    VALUES
      (v_ann_pub_id, v_ann_pub_ver, v_sysadmin, v_dept_hq, 'S2已发布公告', 'S2 legacy published body', 'S2 summary', '{"allActiveUsers":false,"departmentIds":[],"roleIds":[],"userIds":[]}', ARRAY[v_file_id], true, v_now, v_now, v_job_ok, v_sysadmin),
      (v_ann_dft_id, v_ann_dft_ver, v_sysadmin, v_dept_hq, 'S2草稿公告', 'S2 legacy draft body', NULL, '{"allActiveUsers":false,"departmentIds":[],"roleIds":[],"userIds":[]}', ARRAY[]::uuid[], false, v_now, NULL, NULL, NULL);

    INSERT INTO file_links ("Id", "FileId", "ResourceType", "ResourceId", "Purpose", "CreatedById", "CreatedAtUtc")
    VALUES (v_link_id, v_file_id, 'Announcement', v_ann_pub_id::text, 'announcement', v_sysadmin, v_now);

    INSERT INTO notifications ("Id", "RecipientId", "Title", "LinkUrl", "IsRead", "EventKey", "CreatedAtUtc", "ReadAtUtc")
    VALUES (v_notif_id, v_emp_a, 'S2已发布公告', '/notifications', true, 'announcement:' || v_ann_pub_ver::text || ':inbox', v_now, v_now);

    INSERT INTO announcement_recipients ("AnnouncementId", "Version", "Channel", "UserId", "Name", "DepartmentId", "NotificationId", "DeliveredAtUtc", "AcknowledgedAtUtc")
    VALUES (v_ann_pub_id, v_ann_pub_ver, 'inbox', v_emp_a, '张员工', v_dept_a, v_notif_id, v_now, v_now);

    -- 5. System settings overrides & custom dictionary (F09)
    INSERT INTO system_settings ("Key", "Value", "Description", "UpdatedAtUtc", "UpdatedById", "RowVersion")
    VALUES
      ('SiteName', 'S2遗留站点', '系统显示名称', v_now, v_sysadmin, gen_random_uuid()),
      ('ExportRetentionDays', '9', '导出文件保留天数', v_now, v_sysadmin, gen_random_uuid())
    ON CONFLICT ("Key") DO UPDATE
      SET "Value" = EXCLUDED."Value", "UpdatedAtUtc" = EXCLUDED."UpdatedAtUtc", "UpdatedById" = EXCLUDED."UpdatedById", "RowVersion" = gen_random_uuid();

    INSERT INTO dictionary_types ("Id", "Code", "Name", "Description", "IsActive", "CreatedAtUtc", "UpdatedAtUtc", "RowVersion")
    VALUES (v_dict_type, 's2_legacy_dict', 'S2遗留字典', 'For V00 upgrade preservation check', true, v_now, v_now, gen_random_uuid());

    INSERT INTO dictionary_items ("Id", "DictionaryTypeId", "Value", "Label", "SortOrder", "IsActive", "CreatedAtUtc", "UpdatedAtUtc", "RowVersion")
    VALUES
      (v_dict_act, v_dict_type, 's2_active', 'S2启用项', 1, true, v_now, v_now, gen_random_uuid()),
      (v_dict_inact, v_dict_type, 's2_inactive', 'S2停用项', 2, false, v_now, v_now, gen_random_uuid());

    -- 6. Historical jobs & audit events (F10 + F11)
    INSERT INTO jobs ("Id", "JobType", "OwnerId", "Status", "Progress", "Attempts", "MaxAttempts", "DeduplicationKey", "CreatedAtUtc", "UpdatedAtUtc", "RowVersion")
    VALUES
      (v_job_ok, 'positions.export', v_sysadmin, 2, 100, 1, 3, NULL, v_now, v_now, gen_random_uuid()),
      (v_job_fail, 'announcements.deliver', v_sysadmin, 3, 0, 3, 3, 's2-legacy-fail', v_now, v_now, gen_random_uuid());

    INSERT INTO audit_events ("Id", "ActorId", "ActorName", "Action", "ResourceType", "ResourceId", "Outcome", "TraceId", "MetadataJson", "CreatedAtUtc")
    VALUES (v_audit_id, v_sysadmin, '系统管理员', 'announcements.publish', 'Announcement', v_ann_pub_id::text, 'Success', 's2-legacy-trace-001', '{"source":"s2-baseline"}', v_now);
END $$;

-- Capture immutable pre-upgrade V00 snapshot of ALL S2 IDs and counts

CREATE TABLE v00_s2_snapshot_ids (
    table_name text NOT NULL,
    row_id text NOT NULL
);

INSERT INTO v00_s2_snapshot_ids (table_name, row_id)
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

CREATE TABLE v00_s2_snapshot_counts AS
SELECT table_name, count(*)::bigint AS row_count
FROM v00_s2_snapshot_ids
GROUP BY table_name
ORDER BY table_name;

COMMIT;
