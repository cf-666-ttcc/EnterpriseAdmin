#requires -Version 7.4
# Run in a separate pwsh process. Use a disposable PostgreSQL 16 container with a loopback port.
param(
    [Parameter(Mandatory)][string]$Container,
    [Parameter(Mandatory)][string]$FrameworkDll,
    [Parameter(Mandatory)][string]$FullDll,
    [Parameter(Mandatory)][string]$S2FrameworkDll,
    [Parameter(Mandatory)][string]$S2FullDll
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$binding = docker port $Container 5432/tcp
if ($binding -notmatch '^127\.0\.0\.1:(\d+)$') { throw 'Expected one loopback PostgreSQL port.' }
$port = $Matches[1]
if (!$env:PGPASSWORD) { throw 'Set PGPASSWORD for the isolated postgres user.' }
$run = 'v00_' + [guid]::NewGuid().ToString('N').Substring(0, 10)
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:SEED_DEFAULT_PASSWORD = 'Seed1!' + [guid]::NewGuid().ToString('N')
$env:BOOTSTRAP_ADMIN_USERNAME = 's3admin'
$env:BOOTSTRAP_ADMIN_PASSWORD = 'Init1!' + [guid]::NewGuid().ToString('N')
$env:Logging__LogLevel__Default = 'Warning'

function New-CheckDatabase([string]$name) {
    $script:database = "${run}_${name}"
    docker exec $Container createdb -U postgres $database
    $env:ConnectionStrings__DefaultConnection = "Host=127.0.0.1;Port=$port;Database=$database;Username=postgres;Password=$env:PGPASSWORD"
    $env:Storage__LocalPath = Join-Path ([IO.Path]::GetTempPath()) $database
    Write-Host "Checking $database"
}

function Invoke-CheckSql([string]$sql) {
    $sql | docker exec -i $Container psql -X -qAt -v ON_ERROR_STOP=1 -U postgres -d $database
}

function Assert-Rejected([string]$dll, [string]$operation, [string]$reason) {
    $PSNativeCommandUseErrorActionPreference = $false
    $output = dotnet $dll $operation 2>&1 | Out-String
    if ($LASTEXITCODE -eq 0 -or !$output.Contains($reason)) { throw "Unexpected $operation outcome: $output" }
    Write-Host "Rejected $operation as expected ($reason)"
}

function Assert-StableMenus {
    $sql = 'SELECT "Id" FROM menus UNION ALL SELECT "Id" FROM role_menus ORDER BY 1;'
    $before = @(Invoke-CheckSql $sql)
    dotnet $dll --init-menus --preview
    if ((Invoke-CheckSql $sql) -join ',' -ne ($before -join ',')) { throw 'Preview wrote menu data.' }
    dotnet $dll --init-menus
    $once = @(Invoke-CheckSql $sql)
    dotnet $dll --init-menus
    if (!$once.Count -or (Invoke-CheckSql $sql) -join ',' -ne ($once -join ',')) { throw 'Menu drift.' }
}

$history = 'SELECT count(*) FROM "__EFMigrationsHistory";'
foreach ($edition in 'framework', 'full') {
    if ($edition -eq 'framework') {
        $dll, $old, $wrong, $expected = $FrameworkDll, $S2FrameworkDll, $FullDll, 5
    } else {
        $dll, $old, $wrong, $expected = $FullDll, $S2FullDll, $FrameworkDll, 15
    }
    New-CheckDatabase "empty_$edition"
    dotnet $dll --migrate
    dotnet $dll --migrate
    dotnet $dll --bootstrap-admin
    Assert-Rejected $dll '--bootstrap-admin' 'A SystemAdmin user already exists'
    Assert-StableMenus
    $summary = Invoke-CheckSql @'
SELECT (SELECT count(*) FROM users), (SELECT count(*) FROM "__EFMigrationsHistory"),
       count(*) FILTER (WHERE table_name IN ('assets','expense_requests')),
       count(*) FILTER (WHERE table_name IN ('job_schedules','schedule_runs','setting_revisions','module_states'))
FROM information_schema.tables WHERE table_schema='public';
'@
    Write-Host "Fresh $edition $summary"
    if ($summary -ne $(if ($edition -eq 'framework') { '1|5|0|4' } else { '1|15|2|4' })) { throw 'Unexpected empty database.' }

    New-CheckDatabase "seed_$edition"
    dotnet $dll --migrate
    $tables = @('users','roles','departments','menus','positions','role_menus','role_permission_scopes','dictionary_types','dictionary_items')
    if ($edition -eq 'full') { $tables += 'assets','expense_requests','expense_actions' }
    $queries = foreach ($table in $tables) { "SELECT '$table', `"Id`"::text FROM $table" }
    $queries += 'SELECT ''user_roles'', "UserId"::text || '':'' || "RoleId"::text FROM user_roles'
    $queries += 'SELECT ''grants'', to_jsonb(g)::text FROM role_permission_scopes g'
    $queries += 'SELECT ''links'', to_jsonb(m)::text FROM role_menus m'
    $snapshot = ($queries -join ' UNION ALL ') + ' ORDER BY 1, 2;'
    dotnet $dll --seed
    $first = @(Invoke-CheckSql $snapshot)
    dotnet $dll --seed
    $second = @(Invoke-CheckSql $snapshot)
    if (!$first.Count -or (Compare-Object $first $second)) { throw 'Seed ID or grant drift.' }
    Write-Host "Seed stable $edition ($($first.Count) comparisons)"

    New-CheckDatabase "s2_$edition"
    dotnet $old --migrate
    dotnet $old --seed
    Invoke-CheckSql (Get-Content -Raw "$PSScriptRoot/s2-representative.sql")
    if ($edition -eq 'full') { Invoke-CheckSql (Get-Content -Raw "$PSScriptRoot/s2-representative-full-extra.sql") }
    $source = $database
    New-CheckDatabase "upgrade_$edition"
    docker exec $Container pg_dump -U postgres -Fc -f "/tmp/$source.dump" $source
    docker exec $Container pg_restore -U postgres -d $database --exit-on-error "/tmp/$source.dump"
    Assert-Rejected $wrong '--migrate' '迁移历史与'
    if ((Invoke-CheckSql $history) -ne ($expected - 1)) { throw 'Unexpected baseline.' }
    dotnet $dll --migrate
    dotnet $dll --migrate
    Assert-StableMenus
    Invoke-CheckSql (Get-Content -Raw "$PSScriptRoot/v00-verify.sql")
    if ((Invoke-CheckSql $history) -ne $expected) { throw 'Unexpected migration count.' }
    Write-Host "PASS $edition $database -> $expected migrations"
}
