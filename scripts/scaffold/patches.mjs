/**
 * Builds deterministic manual registration instructions, unified patch previews,
 * migration steps, and OpenAPI contract update commands for shared repository files.
 *
 * IMPORTANT: The F13 scaffold tool NEVER auto-edits shared aggregation files
 * (ModuleManifest.cs, ExampleModulesRegistration.cs, EnterpriseAdmin.Api.csproj,
 * features.core.ts, features.full.ts, contractCheck*.ts, tsconfig.framework.json, etc.).
 * It only emits reviewable instructions and patch previews for maintainer/integration-branch handling.
 */

export function buildRegistrationPlan(spec) {
  const { module: mod, entity, permissions, menus } = spec;
  const isFramework = mod.edition === 'framework';

  const backendCatalogPatch = isFramework
    ? {
        file: 'src/server/EnterpriseAdmin.Api/Modules/ModuleManifest.cs',
        category: 'backend-registration',
        action: 'manual-edit',
        summary: `Import EnterpriseAdmin.Api.Modules.${mod.namespace} and append ${mod.namespace}Module.Manifest to ModuleCatalog.BuildCatalog().`,
        patchPreview: [
          `--- a/src/server/EnterpriseAdmin.Api/Modules/ModuleManifest.cs`,
          `+++ b/src/server/EnterpriseAdmin.Api/Modules/ModuleManifest.cs`,
          `@@ using directives @@`,
          `+using EnterpriseAdmin.Api.Modules.${mod.namespace};`,
          `@@ ModuleCatalog.BuildCatalog() @@`,
          `             ProfileModule.Manifest,`,
          `+            ${mod.namespace}Module.Manifest,`,
          `         };`,
        ].join('\n'),
      }
    : {
        file: 'src/server/EnterpriseAdmin.Api/Modules/Examples/ExampleModulesRegistration.cs',
        category: 'backend-registration',
        action: 'manual-edit',
        summary: `Register optional module ${mod.namespace}Module.Manifest in CollectOptionalModules (kept out of Framework edition).`,
        patchPreview: [
          `--- a/src/server/EnterpriseAdmin.Api/Modules/Examples/ExampleModulesRegistration.cs`,
          `+++ b/src/server/EnterpriseAdmin.Api/Modules/Examples/ExampleModulesRegistration.cs`,
          `@@ using directives @@`,
          `+using EnterpriseAdmin.Api.Modules.${mod.namespace};`,
          `@@ ModuleCatalog.CollectOptionalModules @@`,
          `             modules.Add(AssetsModule.Manifest);`,
          `+            modules.Add(${mod.namespace}Module.Manifest);`,
        ].join('\n'),
      };

  const backendCsprojPatch = isFramework
    ? null
    : {
        file: 'src/server/EnterpriseAdmin.Api/EnterpriseAdmin.Api.csproj',
        category: 'backend-build-isolation',
        action: 'manual-edit',
        summary: `Exclude Modules\\${mod.namespace}\\**\\*.cs when IncludeExampleModules=false so Framework builds never compile this optional module.`,
        patchPreview: [
          `--- a/src/server/EnterpriseAdmin.Api/EnterpriseAdmin.Api.csproj`,
          `+++ b/src/server/EnterpriseAdmin.Api/EnterpriseAdmin.Api.csproj`,
          `@@ <ItemGroup Condition="'$(IncludeExampleModules)' == 'false'"> @@`,
          `     <Compile Remove="Modules\\Assets\\**\\*.cs" />`,
          `+    <Compile Remove="Modules\\${mod.namespace}\\**\\*.cs" />`,
        ].join('\n'),
      };

  const frontendRegistryPatch = isFramework
    ? {
        file: 'src/web/src/app/router/features.core.ts',
        category: 'frontend-registration',
        action: 'manual-edit',
        summary: `Import ${mod.camelKey}Feature from '@/features/${mod.key}/routes' and add it to activeFeatures.`,
        patchPreview: [
          `--- a/src/web/src/app/router/features.core.ts`,
          `+++ b/src/web/src/app/router/features.core.ts`,
          `@@ imports @@`,
          ` import { modulesFeature } from '@/features/modules/routes';`,
          `+import { ${mod.camelKey}Feature } from '@/features/${mod.key}/routes';`,
          `@@ activeFeatures @@`,
          `   modulesFeature,`,
          `+  ${mod.camelKey}Feature,`,
          ` ];`,
        ].join('\n'),
      }
    : {
        file: 'src/web/src/app/router/features.full.ts',
        category: 'frontend-registration',
        action: 'manual-edit',
        summary: `Import ${mod.camelKey}Feature from '@/features/${mod.key}/routes' and add it to Full edition activeFeatures only.`,
        patchPreview: [
          `--- a/src/web/src/app/router/features.full.ts`,
          `+++ b/src/web/src/app/router/features.full.ts`,
          `@@ imports @@`,
          ` import { assetsFeature } from '@/features/assets/routes';`,
          `+import { ${mod.camelKey}Feature } from '@/features/${mod.key}/routes';`,
          `@@ activeFeatures @@`,
          `   assetsFeature,`,
          `+  ${mod.camelKey}Feature,`,
          ` ];`,
        ].join('\n'),
      };

  const frontendTsconfigFrameworkPatch = isFramework
    ? null
    : {
        file: 'src/web/tsconfig.framework.json',
        category: 'frontend-build-isolation',
        action: 'manual-edit',
        summary: `Exclude src/features/${mod.key} from tsconfig.framework.json so Framework edition never typechecks or references optional API/types.`,
        patchPreview: [
          `--- a/src/web/tsconfig.framework.json`,
          `+++ b/src/web/tsconfig.framework.json`,
          `@@ "exclude" @@`,
          `     "src/features/assets",`,
          `+    "src/features/${mod.key}",`,
        ].join('\n'),
      };

  const contractCheckFile = isFramework
    ? 'src/web/src/api/contractCheck.ts'
    : 'src/web/src/api/contractCheck.examples.ts';

  const contractCheckPatch = {
    file: contractCheckFile,
    category: 'contract-verification',
    action: 'manual-edit',
    summary: `After regenerating OpenAPI snapshots and TS schemas, add compile-time response/request assertions for ${entity.name}.`,
    patchPreview: [
      `--- a/${contractCheckFile}`,
      `+++ b/${contractCheckFile}`,
      `@@ imports @@`,
      `+import type {`,
      `+  Create${entity.name}Input,`,
      `+  ${entity.name}DetailDto,`,
      `+  ${entity.name}SummaryDto,`,
      `+  Toggle${entity.name}StatusInput,`,
      `+  Update${entity.name}Input,`,
      `+} from '@/features/${mod.key}/types';`,
      `@@ contract assertions @@`,
      `+export type _Check${entity.name}Summary = Expect<`,
      `+  IsResponseContract<${entity.name}SummaryDto, Schemas['${entity.name}SummaryDto']>`,
      `+>;`,
      `+export type _Check${entity.name}Detail = Expect<`,
      `+  IsResponseContract<${entity.name}DetailDto, Schemas['${entity.name}DetailDto']>`,
      `+>;`,
      `+export type _CheckPaged${entity.pluralName} = Expect<`,
      `+  IsResponseContract<PagedResult<${entity.name}SummaryDto>, Schemas['PagedResultOf${entity.name}SummaryDto']>`,
      `+>;`,
      `+export type _CheckCreate${entity.name}Input = Expect<`,
      `+  IsRequestContract<Create${entity.name}Input, Schemas['Create${entity.name}Request']>`,
      `+>;`,
      `+export type _CheckUpdate${entity.name}Input = Expect<`,
      `+  IsRequestContract<Update${entity.name}Input, Schemas['Update${entity.name}Request']>`,
      `+>;`,
      `+export type _CheckToggle${entity.name}StatusInput = Expect<`,
      `+  IsRequestContract<Toggle${entity.name}StatusInput, Schemas['Toggle${entity.name}StatusRequest']>`,
      `+>;`,
    ].join('\n'),
  };

  const i18nPatch = isFramework
    ? {
        file: `src/web/src/shared/i18n/locales/{zh-CN,en-US}/${mod.key}.ts`,
        category: 'i18n-registration',
        action: 'manual-review',
        summary: `For Framework-edition modules, move feature locales into shared/i18n/locales/{zh-CN,en-US}/${mod.key}.ts (and remove registerFeatureMessages from routes.ts) or register feature-local discovery in src/web/scripts/check-i18n.mjs.`,
        patchPreview: [
          `# Option A (Framework core convention):`,
          `#   Move src/web/src/features/${mod.key}/locales/zh-CN.ts -> src/web/src/shared/i18n/locales/zh-CN/${mod.key}.ts`,
          `#   Move src/web/src/features/${mod.key}/locales/en-US.ts -> src/web/src/shared/i18n/locales/en-US/${mod.key}.ts`,
          `#   Remove registerFeatureMessages(...) from src/web/src/features/${mod.key}/routes.ts`,
        ].join('\n'),
      }
    : {
        file: 'src/web/scripts/check-i18n.mjs',
        category: 'i18n-registration',
        action: 'manual-edit',
        summary: `Register optional feature locale allowlist for '${mod.key}' so npm run check:i18n validates features/${mod.key}/locales/{zh-CN,en-US}.ts.`,
        patchPreview: [
          `--- a/src/web/scripts/check-i18n.mjs`,
          `+++ b/src/web/scripts/check-i18n.mjs`,
          `@@ const examples = { @@`,
          `   assets: /^(?:modules\\.name\\.assets$|errors\\.ASSET_\\w+$)/,`,
          `+  '${mod.key}': /^(?:modules\\.name\\.${mod.key.replaceAll('-', '\\-')}$|errors\\.${entity.errorPrefix}_\\w+$)/,`,
        ].join('\n'),
      };

  const archTestPatch = {
    file: 'tests/EnterpriseAdmin.UnitTests/ArchitectureTests.cs',
    category: 'architecture-guardrails',
    action: 'manual-edit-in-test-phase',
    summary: `Add "${mod.namespace}" and DbSet "${entity.pluralName}" to ControlledDbSets_MustBeScopedOrExplicitlyJustified during the post-merge verification phase.`,
    patchPreview: [
      `--- a/tests/EnterpriseAdmin.UnitTests/ArchitectureTests.cs`,
      `+++ b/tests/EnterpriseAdmin.UnitTests/ArchitectureTests.cs`,
      `@@ ControlledDbSets_MustBeScopedOrExplicitlyJustified @@`,
      `   var controlledDbSets = new[] { "ExpenseRequests", "Assets", "Users", "${entity.pluralName}" };`,
      `   // Add "${entity.name}Scope.Query(" and "${entity.name}Scope.Apply(" to scopeGuards`,
      `   // Add "${mod.namespace}" to scanned modules list`,
    ].join('\n'),
  };

  const manualRegistrations = [
    backendCatalogPatch,
    backendCsprojPatch,
    frontendRegistryPatch,
    frontendTsconfigFrameworkPatch,
    contractCheckPatch,
    i18nPatch,
    archTestPatch,
  ].filter(Boolean);

  const menuList = [
    {
      code: menus.menuCode,
      type: 'Menu',
      path: mod.routePath,
      componentKey: mod.componentKey,
      permissionCode: permissions.read,
      enabledInProductionMenuByDefault: false,
    },
    {
      code: menus.createButtonCode,
      type: 'Button',
      parentCode: menus.menuCode,
      permissionCode: permissions.manage,
      enabledInProductionMenuByDefault: false,
    },
    {
      code: menus.editButtonCode,
      type: 'Button',
      parentCode: menus.menuCode,
      permissionCode: permissions.manage,
      enabledInProductionMenuByDefault: false,
    },
    {
      code: menus.toggleButtonCode,
      type: 'Button',
      parentCode: menus.menuCode,
      permissionCode: permissions.manage,
      enabledInProductionMenuByDefault: false,
    },
    ...(menus.deleteButtonCode
      ? [
          {
            code: menus.deleteButtonCode,
            type: 'Button',
            parentCode: menus.menuCode,
            permissionCode: permissions.manage,
            enabledInProductionMenuByDefault: false,
          },
        ]
      : []),
  ];

  const migrationCommands = isFramework
    ? [
        `dotnet ef migrations add Add${mod.namespace} --project src/server/EnterpriseAdmin.Api --context AppDbContext --output-dir Data/FrameworkMigrations -- --IncludeExampleModules=false`,
        `dotnet ef migrations add Add${mod.namespace} --project src/server/EnterpriseAdmin.Api --context AppDbContext --output-dir Data/Migrations`,
      ]
    : [
        `dotnet ef migrations add Add${mod.namespace} --project src/server/EnterpriseAdmin.Api --context AppDbContext --output-dir Data/Migrations`,
      ];

  const contractEntrypoints = {
    openApiRoutePrefix: entity.apiBasePath,
    backendOpenApiDocument: 'src/server/EnterpriseAdmin.Api/obj/openapi/EnterpriseAdmin.Api.json',
    fullEdition: {
      snapshotFile: 'src/web/openapi.json',
      generatedTypesFile: 'src/web/src/api/openapi.generated.ts',
      contractCheckFile: 'src/web/src/api/contractCheck.examples.ts',
      commands: [
        'dotnet build src/server/EnterpriseAdmin.Api/EnterpriseAdmin.Api.csproj -c Release -p:IncludeExampleModules=true -p:MigrationSet=Full -p:OpenApiGenerateDocumentsOnBuild=true',
        'npm --prefix src/web run api:generate -- ../server/EnterpriseAdmin.Api/obj/openapi/EnterpriseAdmin.Api.json',
        'npm --prefix src/web run typecheck',
      ],
    },
    frameworkEdition: {
      snapshotFile: 'src/web/openapi.framework.json',
      generatedTypesFile: 'src/web/src/api/openapi.framework.generated.ts',
      contractCheckFile: 'src/web/src/api/contractCheck.ts',
      commands: [
        'dotnet build src/server/EnterpriseAdmin.Api/EnterpriseAdmin.Api.csproj -c Release -p:IncludeExampleModules=false -p:MigrationSet=Framework -p:OpenApiGenerateDocumentsOnBuild=true',
        'npm --prefix src/web run api:generate:framework -- ../server/EnterpriseAdmin.Api/obj/openapi/EnterpriseAdmin.Api.json',
        'npm --prefix src/web run typecheck:framework',
      ],
    },
    postMergeModuleContractVerification: {
      note: 'check:modules relies on module-contract.json / module-contract.framework.json emitted by EnterpriseAdmin.UnitTests. Do NOT forge contract JSON artifacts; run full cross-edition verification after merging into the integration branch.',
      commands: [
        'dotnet test tests/EnterpriseAdmin.UnitTests/EnterpriseAdmin.UnitTests.csproj -c Release --verbosity minimal',
        'npm --prefix src/web run check:modules -- Release',
        'npm --prefix src/web run check:modules:framework -- Release',
      ],
    },
  };

  return {
    edition: mod.edition,
    permissions: [
      { code: permissions.read, supportsDataScope: true, autoGrantedRoles: [] },
      { code: permissions.manage, supportsDataScope: true, autoGrantedRoles: [] },
    ],
    menus: menuList,
    securityDefaults: {
      allowAnonymous: false,
      defaultCompanyWideScope: false,
      autoGrantRoles: false,
      enabledInProductionMenuByDefault: false,
      dataScopeMode: spec.dataScope.mode,
      note: 'Menu initialization (--init-menus) neither includes source code in a build nor grants role permissions. Assign role permissions and data scopes explicitly after review.',
    },
    migrationGuidance: {
      autoExecutedByScaffold: false,
      databaseAccessedByScaffold: false,
      tableName: entity.tableName,
      commandsAfterReview: migrationCommands,
      exclusionSafetyNote: 'Excluding an unpublished scaffold sample only removes its source, build references, and contract entries. Already-applied migrations and live tables/data are never automatically dropped, rolled back, or purged.',
    },
    manualRegistrations,
    contractEntrypoints,
  };
}
