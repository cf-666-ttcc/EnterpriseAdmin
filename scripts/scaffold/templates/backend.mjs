/**
 * Deterministic backend C# / ASP.NET Core 10 / EF Core template renderer (template v1.0.0).
 *
 * Security & architecture invariants enforced by generated code:
 * - No [AllowAnonymous], every endpoint requires [Authorize] + [ModuleOwner] + [RequirePermission].
 * - Per-operation data scope via IAuthorizationScopeService + ApplyDataScope + scope.CanAccess.
 * - No automatic BuiltInRoleMenus; EnabledInProductionMenuByDefault is always false.
 * - Transactional audit via IAuditWriter.Stage inside the same SaveChangesAsync call.
 * - Optimistic concurrency via IVersionedEntity + RowVersion; soft delete via ISoftDeletable + named query filter.
 * - Clean layer separation: Entities/Services/Persistence never depend on Microsoft.AspNetCore.Mvc;
 *   DTOs never depend on Microsoft.EntityFrameworkCore.
 */

function escapeCsString(value) {
  return String(value)
    .replaceAll('\\', '\\\\')
    .replaceAll('"', '\\"')
    .replaceAll('\r', '\\r')
    .replaceAll('\n', '\\n');
}

function csPropertyType(field) {
  const base = field.typeSpec.csType;
  if (field.required) return base;
  return `${base}?`;
}

function csDtoType(field) {
  const base = field.typeSpec.dtoType;
  if (field.required) return base;
  return `${base}?`;
}

function csEntityDefault(field) {
  if (!field.required) return '';
  if (field.type === 'string' || field.type === 'text') return ' = string.Empty;';
  return '';
}

function csToDtoExpression(field, alias) {
  const expr = `${alias}.${field.pascalName}`;
  if (field.type === 'decimal') {
    return field.required
      ? `${expr}.ToString("0.00", CultureInfo.InvariantCulture)`
      : `${expr}.HasValue ? ${expr}.Value.ToString("0.00", CultureInfo.InvariantCulture) : null`;
  }
  return expr;
}

function csNormalizeStringExpr(expr, required) {
  return required
    ? `${expr}.Trim()`
    : `string.IsNullOrWhiteSpace(${expr}) ? null : ${expr}.Trim()`;
}

function renderDataAnnotations(field) {
  const attrs = [];
  if (field.required) {
    if (field.type === 'string' || field.type === 'text' || field.type === 'decimal') {
      attrs.push(`[Required(ErrorMessage = "${escapeCsString(field.label)}不能为空")]`);
    } else {
      attrs.push('[Required]');
    }
  }
  if ((field.type === 'string' || field.type === 'text') && field.maxLength) {
    attrs.push(`[MaxLength(${field.maxLength})]`);
  }
  if (field.type === 'int' && (field.min !== null || field.max !== null)) {
    const min = field.min ?? -2147483648;
    const max = field.max ?? 2147483647;
    attrs.push(`[Range(${min}, ${max})]`);
  }
  return attrs.length > 0 ? `${attrs.join(' ')} ` : '';
}

function renderModuleFile(spec) {
  const { module: mod, entity, permissions, menus, auditMetadataKeys } = spec;
  const menuLines = [
    `            new("${menus.menuCode}", MenuType.Menu, "${escapeCsString(mod.displayName)}", ${mod.parentMenuCode ? `"${escapeCsString(mod.parentMenuCode)}"` : 'null'}, "${mod.routePath}", "${mod.componentKey}", "${mod.menuIcon}", Read, ${mod.menuSortOrder}, EnabledInProductionMenuByDefault: false),`,
    `            new("${menus.createButtonCode}", MenuType.Button, "新建${escapeCsString(entity.displayName)}", "${menus.menuCode}", null, null, null, Manage, 10, EnabledInProductionMenuByDefault: false),`,
    `            new("${menus.editButtonCode}", MenuType.Button, "编辑${escapeCsString(entity.displayName)}", "${menus.menuCode}", null, null, null, Manage, 20, EnabledInProductionMenuByDefault: false),`,
    `            new("${menus.toggleButtonCode}", MenuType.Button, "启停${escapeCsString(entity.displayName)}", "${menus.menuCode}", null, null, null, Manage, 30, EnabledInProductionMenuByDefault: false),`,
  ];
  if (menus.deleteButtonCode) {
    menuLines.push(
      `            new("${menus.deleteButtonCode}", MenuType.Button, "删除${escapeCsString(entity.displayName)}", "${menus.menuCode}", null, null, null, Manage, 40, EnabledInProductionMenuByDefault: false),`,
    );
  }

  const auditKeyLiteral = auditMetadataKeys.length > 0
    ? `[${auditMetadataKeys.map((k) => `"${escapeCsString(k)}"`).join(', ')}]`
    : '[]';

  return `// Scaffolded by enterprise-admin-scaffold (templateVersion: ${spec.templateVersion})
using EnterpriseAdmin.Api.Modules.${mod.namespace}.Persistence;
using EnterpriseAdmin.Api.Modules.${mod.namespace}.Services;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;

namespace EnterpriseAdmin.Api.Modules.${mod.namespace};

public static class ${mod.namespace}Module
{
    public const string Read = "${permissions.read}";
    public const string Manage = "${permissions.manage}";

    public static readonly ModuleManifest Manifest = new(
        Key: "${mod.key}",
        DisplayName: "${escapeCsString(mod.displayName)}",
        Permissions:
        [
            new(Read, "${mod.permissionPrefix}", "read", "查看${escapeCsString(mod.displayName)}", true),
            new(Manage, "${mod.permissionPrefix}", "manage", "管理${escapeCsString(mod.displayName)}", true),
        ],
        Menus:
        [
${menuLines.join('\n')}
        ],
        RegisterServices: services => services.AddScoped<${entity.name}Service>(),
        ConfigureModel: model => model.ApplyConfiguration(new ${entity.name}Configuration()),
        AuditMetadataKeys: ${auditKeyLiteral},
        BuiltInRoleMenus: null,
        Version: "1.0.0",
        IsRequired: false,
        Dependencies: ["core", "organization", "permissions", "audit"]);
}
`;
}

function renderEntityFile(spec) {
  const { module: mod, entity, fields } = spec;
  const usings = [
    'using EnterpriseAdmin.Api.Common.Errors;',
    ...(entity.softDelete ? ['using EnterpriseAdmin.Api.Common.Persistence;'] : []),
    'using EnterpriseAdmin.Api.Modules.Organization.Entities;',
  ];

  const interfaces = entity.softDelete
    ? 'IVersionedEntity, ISoftDeletable'
    : 'IVersionedEntity';

  const businessProps = fields.map(
    (f) => `    public ${csPropertyType(f)} ${f.pascalName} { get; set; }${csEntityDefault(f)}`,
  );

  const softDeleteProps = entity.softDelete
    ? [
        '    public bool IsDeleted { get; set; }',
        '    public DateTime? DeletedAtUtc { get; set; }',
        '    public Guid? DeletedByUserId { get; set; }',
      ]
    : [];

  return `// Scaffolded by enterprise-admin-scaffold (templateVersion: ${spec.templateVersion})
${usings.join('\n')}

namespace EnterpriseAdmin.Api.Modules.${mod.namespace}.Entities;

public sealed class ${entity.name} : ${interfaces}
{
    public string ConcurrencyErrorCode => "${entity.errorPrefix}_VERSION_CONFLICT";
    public string ConcurrencyErrorTitle => "${escapeCsString(entity.displayName)}已变更";
    public string ConcurrencyErrorDetail => "数据已被其他人修改，请刷新后重试。";

    public Guid Id { get; set; }
${businessProps.join('\n')}
    public Guid DepartmentId { get; set; }
    public Department? Department { get; set; }
    public Guid OwnerUserId { get; set; }
    public bool IsActive { get; set; } = true;
    public Guid RowVersion { get; set; } = Guid.NewGuid();
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
${softDeleteProps.length > 0 ? `${softDeleteProps.join('\n')}\n` : ''}}
`;
}

function renderConfigurationFile(spec) {
  const { module: mod, entity, fields } = spec;
  const usings = [
    ...(entity.softDelete ? ['using EnterpriseAdmin.Api.Common.Persistence;'] : []),
    `using EnterpriseAdmin.Api.Modules.${mod.namespace}.Entities;`,
    'using Microsoft.EntityFrameworkCore;',
    'using Microsoft.EntityFrameworkCore.Metadata.Builders;',
  ];

  const propConfigs = [];
  for (const f of fields) {
    const chain = [];
    if ((f.type === 'string' || f.type === 'text') && f.maxLength) {
      chain.push(`.HasMaxLength(${f.maxLength})`);
    }
    if (f.type === 'decimal') {
      chain.push('.HasPrecision(18, 2)');
    }
    if (f.required && (f.type === 'string' || f.type === 'text')) {
      chain.push('.IsRequired()');
    }
    if (chain.length > 0) {
      propConfigs.push(`        entity.Property(e => e.${f.pascalName})${chain.join('')};`);
    }
  }

  const uniqueIndexConfigs = fields
    .filter((f) => f.unique)
    .map((f) =>
      entity.softDelete
        ? `        entity.HasIndex(e => e.${f.pascalName}).IsUnique().HasFilter("\\"IsDeleted\\" = false");`
        : `        entity.HasIndex(e => e.${f.pascalName}).IsUnique();`,
    );

  const softDeleteConfig = entity.softDelete
    ? [
        '        entity.Property(e => e.IsDeleted).HasDefaultValue(false);',
        '        entity.HasQueryFilter(QueryFilterNames.SoftDelete, e => !e.IsDeleted);',
      ]
    : [];

  return `// Scaffolded by enterprise-admin-scaffold (templateVersion: ${spec.templateVersion})
${usings.join('\n')}

namespace EnterpriseAdmin.Api.Modules.${mod.namespace}.Persistence;

internal sealed class ${entity.name}Configuration : IEntityTypeConfiguration<${entity.name}>
{
    public void Configure(EntityTypeBuilder<${entity.name}> entity)
    {
        entity.ToTable("${entity.tableName}");
        entity.HasKey(e => e.Id);
${propConfigs.join('\n')}
        entity.Property(e => e.RowVersion).IsConcurrencyToken();
${softDeleteConfig.length > 0 ? `${softDeleteConfig.join('\n')}\n` : ''}${uniqueIndexConfigs.length > 0 ? `${uniqueIndexConfigs.join('\n')}\n` : ''}        entity.HasIndex(e => new { e.DepartmentId, e.IsActive, e.UpdatedAtUtc });
        entity.HasIndex(e => e.OwnerUserId);
        entity.HasOne(e => e.Department)
            .WithMany()
            .HasForeignKey(e => e.DepartmentId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
`;
}

function renderDbContextPartialFile(spec) {
  const { module: mod, entity } = spec;
  return `// Scaffolded by enterprise-admin-scaffold (templateVersion: ${spec.templateVersion})
using EnterpriseAdmin.Api.Modules.${mod.namespace}.Entities;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Data;

public sealed partial class AppDbContext
{
    public DbSet<${entity.name}> ${entity.pluralName} => Set<${entity.name}>();
}
`;
}

function renderDtosFile(spec) {
  const { module: mod, entity, fields } = spec;
  const listFields = fields.filter((f) => f.showInList);
  const editableFields = fields.filter((f) => f.editable);

  const summaryParams = [
    '    Guid Id,',
    ...listFields.map((f) => `    ${csDtoType(f)} ${f.pascalName},`),
    '    Guid DepartmentId,',
    '    string DepartmentName,',
    '    Guid OwnerUserId,',
    '    bool IsActive,',
    '    string RowVersion,',
    '    DateTime UpdatedAtUtc',
  ];

  const detailParams = [
    '    Guid Id,',
    ...fields.map((f) => `    ${csDtoType(f)} ${f.pascalName},`),
    '    Guid DepartmentId,',
    '    string DepartmentName,',
    '    Guid OwnerUserId,',
    '    bool IsActive,',
    '    string RowVersion,',
    '    DateTime CreatedAtUtc,',
    '    DateTime UpdatedAtUtc',
  ];

  const createParams = [
    ...fields.map((f) => `    ${renderDataAnnotations(f)}${csDtoType(f)} ${f.pascalName},`),
    '    Guid? DepartmentId',
  ];

  const updateParams = [
    ...editableFields.map((f) => `    ${renderDataAnnotations(f)}${csDtoType(f)} ${f.pascalName},`),
    '    [Required(ErrorMessage = "缺少版本号")] string RowVersion',
  ];

  return `// Scaffolded by enterprise-admin-scaffold (templateVersion: ${spec.templateVersion})
using System.ComponentModel.DataAnnotations;

namespace EnterpriseAdmin.Api.Modules.${mod.namespace}.Dtos;

public sealed record ${entity.name}SummaryDto(
${summaryParams.join('\n')});

public sealed record ${entity.name}DetailDto(
${detailParams.join('\n')});

public sealed record Create${entity.name}Request(
${createParams.join('\n')});

public sealed record Update${entity.name}Request(
${updateParams.join('\n')});

public sealed record Toggle${entity.name}StatusRequest(
    bool IsActive,
    [Required(ErrorMessage = "缺少版本号")] string RowVersion,
    [MaxLength(300)] string? Reason = null);
`;
}

function renderScopeFile(spec) {
  const { module: mod, entity } = spec;
  return `// Scaffolded by enterprise-admin-scaffold (templateVersion: ${spec.templateVersion})
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.${mod.namespace}.Entities;
using EnterpriseAdmin.Api.Modules.Permissions;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.${mod.namespace}.Services;

internal static class ${entity.name}Scope
{
    public static IQueryable<${entity.name}> Query(
        AppDbContext db,
        Guid currentUserId,
        EffectiveDataScope scope,
        bool trackChanges = false) =>
        Apply(trackChanges ? db.${entity.pluralName} : db.${entity.pluralName}.AsNoTracking(), currentUserId, scope);

    public static IQueryable<${entity.name}> Apply(
        IQueryable<${entity.name}> query,
        Guid currentUserId,
        EffectiveDataScope scope) =>
        query.ApplyDataScope(currentUserId, scope, e => e.OwnerUserId, e => e.DepartmentId);
}
`;
}

function renderServiceFile(spec) {
  const { module: mod, entity, fields, auditMetadataKeys } = spec;
  const hasDecimal = fields.some((f) => f.type === 'decimal');
  const listFields = fields.filter((f) => f.showInList);
  const searchableFields = fields.filter((f) => f.searchable);
  const sortableFields = fields.filter((f) => f.sortable);
  const uniqueFields = fields.filter((f) => f.unique);
  const editableFields = fields.filter((f) => f.editable);

  const usings = [
    ...(hasDecimal ? ['using System.Globalization;'] : []),
    'using EnterpriseAdmin.Api.Common.Errors;',
    'using EnterpriseAdmin.Api.Common.Models;',
    'using EnterpriseAdmin.Api.Data;',
    `using EnterpriseAdmin.Api.Modules.${mod.namespace}.Dtos;`,
    `using EnterpriseAdmin.Api.Modules.${mod.namespace}.Entities;`,
    'using EnterpriseAdmin.Api.Modules.Audit.Services;',
    'using EnterpriseAdmin.Api.Modules.Permissions.Services;',
    'using Microsoft.EntityFrameworkCore;',
  ];

  // Keyword filter block
  let keywordBlock = '';
  if (searchableFields.length > 0) {
    const predicates = searchableFields.map((f) =>
      f.required
        ? `EF.Functions.ILike(e.${f.pascalName}, term, "!")`
        : `(e.${f.pascalName} != null && EF.Functions.ILike(e.${f.pascalName}, term, "!"))`,
    );
    keywordBlock = `
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var term = SearchPattern.ContainsLiteral(keyword.Trim());
            query = query.Where(e => ${predicates.join(' || ')});
        }
`;
  }

  // Whitelist sort switch + stable secondary sort by Id
  const sortCases = [
    ...sortableFields.map(
      (f) =>
        `            ("${f.name.toLowerCase()}", false) => query.OrderBy(e => e.${f.pascalName}).ThenBy(e => e.Id),\n            ("${f.name.toLowerCase()}", true) => query.OrderByDescending(e => e.${f.pascalName}).ThenByDescending(e => e.Id),`,
    ),
    '            ("createdatutc", false) => query.OrderBy(e => e.CreatedAtUtc).ThenBy(e => e.Id),',
    '            ("createdatutc", true) => query.OrderByDescending(e => e.CreatedAtUtc).ThenByDescending(e => e.Id),',
    '            ("updatedatutc", false) => query.OrderBy(e => e.UpdatedAtUtc).ThenBy(e => e.Id),',
    '            _ => query.OrderByDescending(e => e.UpdatedAtUtc).ThenByDescending(e => e.Id),',
  ];

  const summaryProjection = [
    '                e.Id,',
    ...listFields.map((f) => `                ${csToDtoExpression(f, 'e')},`),
    '                e.DepartmentId,',
    '                e.Department != null ? e.Department.Name : string.Empty,',
    '                e.OwnerUserId,',
    '                e.IsActive,',
    '                e.RowVersion.ToString(),',
    '                e.UpdatedAtUtc',
  ];

  const detailProjection = [
    '                e.Id,',
    ...fields.map((f) => `                ${csToDtoExpression(f, 'e')},`),
    '                e.DepartmentId,',
    '                e.Department != null ? e.Department.Name : string.Empty,',
    '                e.OwnerUserId,',
    '                e.IsActive,',
    '                e.RowVersion.ToString(),',
    '                e.CreatedAtUtc,',
    '                e.UpdatedAtUtc',
  ];

  const mapToDetailArgs = [
    '            entity.Id,',
    ...fields.map((f) => `            ${csToDtoExpression(f, 'entity')},`),
    '            entity.DepartmentId,',
    '            departmentName,',
    '            entity.OwnerUserId,',
    '            entity.IsActive,',
    '            entity.RowVersion.ToString(),',
    '            entity.CreatedAtUtc,',
    '            entity.UpdatedAtUtc',
  ];

  // Parse/normalize create inputs
  const createPrepLines = [];
  const createAssignLines = [];
  for (const f of fields) {
    const localVar = `val_${f.name}`;
    if (f.type === 'string' || f.type === 'text') {
      createPrepLines.push(`        var ${localVar} = ${csNormalizeStringExpr(`request.${f.pascalName}`, f.required)};`);
      createAssignLines.push(`            ${f.pascalName} = ${localVar},`);
    } else if (f.type === 'decimal') {
      const minArg = f.min !== null ? `${f.min}m` : 'null';
      const maxArg = f.max !== null ? `${f.max}m` : 'null';
      if (f.required) {
        createPrepLines.push(
          `        var ${localVar} = ParseRequiredDecimal(request.${f.pascalName}, "${f.name}", "${escapeCsString(f.label)}", ${minArg}, ${maxArg});`,
        );
      } else {
        createPrepLines.push(
          `        var ${localVar} = ParseOptionalDecimal(request.${f.pascalName}, "${f.name}", "${escapeCsString(f.label)}", ${minArg}, ${maxArg});`,
        );
      }
      createAssignLines.push(`            ${f.pascalName} = ${localVar},`);
    } else {
      createAssignLines.push(`            ${f.pascalName} = request.${f.pascalName},`);
    }
  }

  // Unique checks on create
  const createUniqueBlocks = uniqueFields.map((f) => {
    const valRef = f.type === 'string' || f.type === 'text' ? `val_${f.name}` : `request.${f.pascalName}`;
    const errCode = `${entity.errorPrefix}_${f.snakeName.toUpperCase()}_DUPLICATE`;
    if (f.required) {
      return `        if (await _dbContext.${entity.pluralName}.AnyAsync(e => e.${f.pascalName} == ${valRef}, ct))
        {
            throw ApiException.Conflict("${errCode}", $"${escapeCsString(f.label)} '{{{valRef}}}' 已存在。");
        }`;
    }
    return `        if (${valRef} is not null && await _dbContext.${entity.pluralName}.AnyAsync(e => e.${f.pascalName} == ${valRef}, ct))
        {
            throw ApiException.Conflict("${errCode}", $"${escapeCsString(f.label)} '{{{valRef}}}' 已存在。");
        }`;
  });

  // Update prep, unique checks, assignments
  const updatePrepLines = [];
  const updateUniqueBlocks = [];
  const updateAssignLines = [];
  for (const f of editableFields) {
    const localVar = `val_${f.name}`;
    if (f.type === 'string' || f.type === 'text') {
      updatePrepLines.push(`        var ${localVar} = ${csNormalizeStringExpr(`request.${f.pascalName}`, f.required)};`);
      if (f.unique) {
        const errCode = `${entity.errorPrefix}_${f.snakeName.toUpperCase()}_DUPLICATE`;
        const cond = f.required
          ? `!string.Equals(entity.${f.pascalName}, ${localVar}, StringComparison.Ordinal)`
          : `${localVar} is not null && !string.Equals(entity.${f.pascalName}, ${localVar}, StringComparison.Ordinal)`;
        updateUniqueBlocks.push(`        if (${cond} && await _dbContext.${entity.pluralName}.AnyAsync(e => e.Id != entity.Id && e.${f.pascalName} == ${localVar}, ct))
        {
            throw ApiException.Conflict("${errCode}", $"${escapeCsString(f.label)} '{{{localVar}}}' 已存在。");
        }`);
      }
      updateAssignLines.push(`        entity.${f.pascalName} = ${localVar};`);
    } else if (f.type === 'decimal') {
      const minArg = f.min !== null ? `${f.min}m` : 'null';
      const maxArg = f.max !== null ? `${f.max}m` : 'null';
      if (f.required) {
        updatePrepLines.push(
          `        var ${localVar} = ParseRequiredDecimal(request.${f.pascalName}, "${f.name}", "${escapeCsString(f.label)}", ${minArg}, ${maxArg});`,
        );
      } else {
        updatePrepLines.push(
          `        var ${localVar} = ParseOptionalDecimal(request.${f.pascalName}, "${f.name}", "${escapeCsString(f.label)}", ${minArg}, ${maxArg});`,
        );
      }
      updateAssignLines.push(`        entity.${f.pascalName} = ${localVar};`);
    } else {
      if (f.unique) {
        const errCode = `${entity.errorPrefix}_${f.snakeName.toUpperCase()}_DUPLICATE`;
        const valExpr = `request.${f.pascalName}`;
        const cond = f.required
          ? `entity.${f.pascalName} != ${valExpr}`
          : `${valExpr} is not null && entity.${f.pascalName} != ${valExpr}`;
        updateUniqueBlocks.push(`        if (${cond} && await _dbContext.${entity.pluralName}.AnyAsync(e => e.Id != entity.Id && e.${f.pascalName} == ${valExpr}, ct))
        {
            throw ApiException.Conflict("${errCode}", $"${escapeCsString(f.label)} '{{{valExpr}}}' 已存在。");
        }`);
      }
      updateAssignLines.push(`        entity.${f.pascalName} = request.${f.pascalName};`);
    }
  }

  // Audit metadata helper lines
  const auditEntries = [
    '                ["departmentId"] = entity.DepartmentId,',
    ...auditMetadataKeys.map((key) => {
      const f = fields.find((item) => item.name === key);
      return `                ["${key}"] = entity.${f.pascalName},`;
    }),
  ];

  const deleteMethod = entity.softDelete
    ? `
    public async Task DeleteAsync(Guid userId, string traceId, Guid id, string? rowVersion, CancellationToken ct)
    {
        var (actor, scope) = await _authScope.RequirePermissionWithContextAsync(userId, ${mod.namespace}Module.Manage, ct);

        var entity = await ${entity.name}Scope.Query(_dbContext, actor.UserId, scope, trackChanges: true)
            .FirstOrDefaultAsync(e => e.Id == id, ct);

        if (entity is null)
        {
            throw ApiException.NotFound("${entity.errorPrefix}_NOT_FOUND", "${escapeCsString(entity.displayName)}不存在或超出管理范围。");
        }

        entity.CheckVersion(rowVersion);

        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        entity.IsDeleted = true;
        entity.DeletedAtUtc = utcNow;
        entity.DeletedByUserId = actor.UserId;
        entity.RowVersion = Guid.NewGuid();
        entity.UpdatedAtUtc = utcNow;

        _auditWriter.Stage(
            actor.UserId,
            actor.DisplayName,
            "${mod.permissionPrefix}.deleted",
            "${entity.name}",
            entity.Id.ToString(),
            "Success",
            traceId,
            new Dictionary<string, object?>
            {
${auditEntries.join('\n')}
            });

        await _dbContext.SaveChangesAsync(ct);
    }
`
    : '';

  const decimalHelpers = hasDecimal
    ? `
    private static decimal ParseRequiredDecimal(string raw, string fieldName, string label, decimal? min, decimal? max)
    {
        if (!decimal.TryParse(raw?.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed))
        {
            throw ApiException.BadRequest(
                "${entity.errorPrefix}_INVALID_NUMBER",
                $"{label}格式不正确。",
                new Dictionary<string, string[]> { [fieldName] = [$"{label}必须是合法数字。"] });
        }

        ValidateDecimalRange(parsed, fieldName, label, min, max);
        return decimal.Round(parsed, 2, MidpointRounding.AwayFromZero);
    }

    private static decimal? ParseOptionalDecimal(string? raw, string fieldName, string label, decimal? min, decimal? max)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        return ParseRequiredDecimal(raw, fieldName, label, min, max);
    }

    private static void ValidateDecimalRange(decimal value, string fieldName, string label, decimal? min, decimal? max)
    {
        if (min.HasValue && value < min.Value)
        {
            throw ApiException.BadRequest(
                "${entity.errorPrefix}_OUT_OF_RANGE",
                $"{label}不能小于 {min.Value}。",
                new Dictionary<string, string[]> { [fieldName] = [$"{label}不能小于 {min.Value}。"] });
        }

        if (max.HasValue && value > max.Value)
        {
            throw ApiException.BadRequest(
                "${entity.errorPrefix}_OUT_OF_RANGE",
                $"{label}不能大于 {max.Value}。",
                new Dictionary<string, string[]> { [fieldName] = [$"{label}不能大于 {max.Value}。"] });
        }
    }
`
    : '';

  return `// Scaffolded by enterprise-admin-scaffold (templateVersion: ${spec.templateVersion})
${usings.join('\n')}

namespace EnterpriseAdmin.Api.Modules.${mod.namespace}.Services;

public sealed class ${entity.name}Service
{
    private readonly AppDbContext _dbContext;
    private readonly IAuthorizationScopeService _authScope;
    private readonly IAuditWriter _auditWriter;
    private readonly TimeProvider _timeProvider;

    public ${entity.name}Service(
        AppDbContext dbContext,
        IAuthorizationScopeService authScope,
        IAuditWriter auditWriter,
        TimeProvider? timeProvider = null)
    {
        _dbContext = dbContext;
        _authScope = authScope;
        _auditWriter = auditWriter;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<PagedResult<${entity.name}SummaryDto>> ListAsync(
        Guid userId,
        string? keyword,
        Guid? departmentId,
        bool? isActive,
        string? sortBy = null,
        string? sortDir = null,
        int page = 1,
        int pageSize = 20,
        CancellationToken ct = default)
    {
        (page, pageSize) = PaginationHelper.Normalize(page, pageSize);

        var (actor, scope) = await _authScope.RequirePermissionWithContextAsync(userId, ${mod.namespace}Module.Read, ct);

        var query = ${entity.name}Scope.Query(_dbContext, actor.UserId, scope);
${keywordBlock}
        if (departmentId.HasValue)
        {
            query = query.Where(e => e.DepartmentId == departmentId.Value);
        }

        if (isActive.HasValue)
        {
            query = query.Where(e => e.IsActive == isActive.Value);
        }

        var desc = !string.Equals(sortDir, "asc", StringComparison.OrdinalIgnoreCase);
        var ordered = (sortBy?.Trim().ToLowerInvariant(), desc) switch
        {
${sortCases.join('\n')}
        };

        var total = await query.CountAsync(ct);
        var items = await ordered
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(e => new ${entity.name}SummaryDto(
${summaryProjection.join('\n')}))
            .ToListAsync(ct);

        return new PagedResult<${entity.name}SummaryDto>(items, page, pageSize, total);
    }

    public async Task<${entity.name}DetailDto> GetByIdAsync(Guid userId, Guid id, CancellationToken ct)
    {
        var (actor, scope) = await _authScope.RequirePermissionWithContextAsync(userId, ${mod.namespace}Module.Read, ct);

        var item = await ${entity.name}Scope.Query(_dbContext, actor.UserId, scope)
            .Where(e => e.Id == id)
            .Select(e => new ${entity.name}DetailDto(
${detailProjection.join('\n')}))
            .FirstOrDefaultAsync(ct);

        if (item is null)
        {
            throw ApiException.NotFound("${entity.errorPrefix}_NOT_FOUND", "${escapeCsString(entity.displayName)}不存在或无权访问。");
        }

        return item;
    }

    public async Task<${entity.name}DetailDto> CreateAsync(
        Guid userId,
        string traceId,
        Create${entity.name}Request request,
        CancellationToken ct)
    {
        var (actor, scope) = await _authScope.RequirePermissionWithContextAsync(userId, ${mod.namespace}Module.Manage, ct);

        var targetDepartmentId = request.DepartmentId ?? actor.DepartmentId;
        if (!targetDepartmentId.HasValue)
        {
            throw ApiException.BadRequest("${entity.errorPrefix}_DEPARTMENT_REQUIRED", "必须指定所属部门。");
        }

        if (!scope.CanAccess(actor.UserId, actor.UserId, targetDepartmentId.Value))
        {
            throw ApiException.NotFound("${entity.errorPrefix}_DEPARTMENT_OUT_OF_SCOPE", "目标部门不存在或超出管理范围。");
        }

        var department = await _dbContext.Departments
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == targetDepartmentId.Value, ct);
        if (department is null)
        {
            throw ApiException.NotFound("DEPARTMENT_NOT_FOUND", "目标部门不存在。");
        }
${createPrepLines.length > 0 ? `\n${createPrepLines.join('\n')}\n` : ''}${createUniqueBlocks.length > 0 ? `\n${createUniqueBlocks.join('\n')}\n` : ''}
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var entity = new ${entity.name}
        {
            Id = Guid.CreateVersion7(),
${createAssignLines.join('\n')}
            DepartmentId = targetDepartmentId.Value,
            OwnerUserId = actor.UserId,
            IsActive = true,
            RowVersion = Guid.NewGuid(),
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow
        };

        _dbContext.${entity.pluralName}.Add(entity);
        _auditWriter.Stage(
            actor.UserId,
            actor.DisplayName,
            "${mod.permissionPrefix}.created",
            "${entity.name}",
            entity.Id.ToString(),
            "Success",
            traceId,
            new Dictionary<string, object?>
            {
${auditEntries.join('\n')}
            });

        await _dbContext.SaveChangesAsync(ct);

        return MapDetail(entity, department.Name);
    }

    public async Task<${entity.name}DetailDto> UpdateAsync(
        Guid userId,
        string traceId,
        Guid id,
        Update${entity.name}Request request,
        CancellationToken ct)
    {
        var (actor, scope) = await _authScope.RequirePermissionWithContextAsync(userId, ${mod.namespace}Module.Manage, ct);

        var entity = await ${entity.name}Scope.Query(_dbContext, actor.UserId, scope, trackChanges: true)
            .Include(e => e.Department)
            .FirstOrDefaultAsync(e => e.Id == id, ct);

        if (entity is null)
        {
            throw ApiException.NotFound("${entity.errorPrefix}_NOT_FOUND", "${escapeCsString(entity.displayName)}不存在或超出管理范围。");
        }

        entity.CheckVersion(request.RowVersion);
${updatePrepLines.length > 0 ? `\n${updatePrepLines.join('\n')}\n` : ''}${updateUniqueBlocks.length > 0 ? `\n${updateUniqueBlocks.join('\n')}\n` : ''}
${updateAssignLines.join('\n')}
        entity.RowVersion = Guid.NewGuid();
        entity.UpdatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;

        _auditWriter.Stage(
            actor.UserId,
            actor.DisplayName,
            "${mod.permissionPrefix}.updated",
            "${entity.name}",
            entity.Id.ToString(),
            "Success",
            traceId,
            new Dictionary<string, object?>
            {
${auditEntries.join('\n')}
            });

        await _dbContext.SaveChangesAsync(ct);

        return MapDetail(entity, entity.Department?.Name ?? string.Empty);
    }

    public async Task<${entity.name}DetailDto> SetActiveAsync(
        Guid userId,
        string traceId,
        Guid id,
        Toggle${entity.name}StatusRequest request,
        CancellationToken ct)
    {
        var (actor, scope) = await _authScope.RequirePermissionWithContextAsync(userId, ${mod.namespace}Module.Manage, ct);

        var entity = await ${entity.name}Scope.Query(_dbContext, actor.UserId, scope, trackChanges: true)
            .Include(e => e.Department)
            .FirstOrDefaultAsync(e => e.Id == id, ct);

        if (entity is null)
        {
            throw ApiException.NotFound("${entity.errorPrefix}_NOT_FOUND", "${escapeCsString(entity.displayName)}不存在或超出管理范围。");
        }

        entity.CheckVersion(request.RowVersion);

        if (entity.IsActive == request.IsActive)
        {
            return MapDetail(entity, entity.Department?.Name ?? string.Empty);
        }

        entity.IsActive = request.IsActive;
        entity.RowVersion = Guid.NewGuid();
        entity.UpdatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;

        _auditWriter.Stage(
            actor.UserId,
            actor.DisplayName,
            request.IsActive ? "${mod.permissionPrefix}.activated" : "${mod.permissionPrefix}.deactivated",
            "${entity.name}",
            entity.Id.ToString(),
            "Success",
            traceId,
            new Dictionary<string, object?>
            {
${auditEntries.join('\n')}
                ["reason"] = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim(),
            });

        await _dbContext.SaveChangesAsync(ct);

        return MapDetail(entity, entity.Department?.Name ?? string.Empty);
    }
${deleteMethod}
    private static ${entity.name}DetailDto MapDetail(${entity.name} entity, string departmentName) =>
        new(
${mapToDetailArgs.join('\n')});
${decimalHelpers}}
`;
}

function renderControllerFile(spec) {
  const { module: mod, entity } = spec;
  const deleteAction = entity.softDelete
    ? `
    [HttpDelete("{id:guid}")]
    [RequirePermission(${mod.namespace}Module.Manage)]
    public async Task<IActionResult> Delete(Guid id, [FromQuery] string? rowVersion, CancellationToken ct)
    {
        await service.DeleteAsync(User.GetRequiredUserId(), HttpContext.TraceIdentifier, id, rowVersion, ct);
        return NoContent();
    }
`
    : '';

  return `// Scaffolded by enterprise-admin-scaffold (templateVersion: ${spec.templateVersion})
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.${mod.namespace}.Dtos;
using EnterpriseAdmin.Api.Modules.${mod.namespace}.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EnterpriseAdmin.Api.Modules.${mod.namespace}.Controllers;

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/${entity.apiResource}")]
[Authorize]
[ModuleOwner("${mod.key}")]
public sealed class ${entity.pluralName}Controller(${entity.name}Service service) : ControllerBase
{
    [HttpGet]
    [RequirePermission(${mod.namespace}Module.Read)]
    public async Task<ActionResult<PagedResult<${entity.name}SummaryDto>>> List(
        [FromQuery] string? keyword,
        [FromQuery] Guid? departmentId,
        [FromQuery] bool? isActive,
        [FromQuery] string? sortBy,
        [FromQuery] string? sortDir,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        return Ok(await service.ListAsync(
            User.GetRequiredUserId(),
            keyword,
            departmentId,
            isActive,
            sortBy,
            sortDir,
            page,
            pageSize,
            ct));
    }

    [HttpGet("{id:guid}")]
    [RequirePermission(${mod.namespace}Module.Read)]
    public async Task<ActionResult<${entity.name}DetailDto>> GetById(Guid id, CancellationToken ct)
    {
        return Ok(await service.GetByIdAsync(User.GetRequiredUserId(), id, ct));
    }

    [HttpPost]
    [RequirePermission(${mod.namespace}Module.Manage)]
    public async Task<ActionResult<${entity.name}DetailDto>> Create([FromBody] Create${entity.name}Request request, CancellationToken ct)
    {
        var dto = await service.CreateAsync(User.GetRequiredUserId(), HttpContext.TraceIdentifier, request, ct);
        return CreatedAtAction(nameof(GetById), new { id = dto.Id }, dto);
    }

    [HttpPut("{id:guid}")]
    [RequirePermission(${mod.namespace}Module.Manage)]
    public async Task<ActionResult<${entity.name}DetailDto>> Update(Guid id, [FromBody] Update${entity.name}Request request, CancellationToken ct)
    {
        return Ok(await service.UpdateAsync(User.GetRequiredUserId(), HttpContext.TraceIdentifier, id, request, ct));
    }

    [HttpPost("{id:guid}/status")]
    [RequirePermission(${mod.namespace}Module.Manage)]
    public async Task<ActionResult<${entity.name}DetailDto>> SetActive(
        Guid id,
        [FromBody] Toggle${entity.name}StatusRequest request,
        CancellationToken ct)
    {
        return Ok(await service.SetActiveAsync(User.GetRequiredUserId(), HttpContext.TraceIdentifier, id, request, ct));
    }
${deleteAction}}
`;
}

/**
 * Produces deterministic backend file entries sorted by workspace-relative POSIX path.
 */
export function renderBackendFiles(spec) {
  const { module: mod, entity } = spec;
  const base = `src/server/EnterpriseAdmin.Api/Modules/${mod.namespace}`;

  return [
    {
      relativePath: `${base}/${mod.namespace}Module.cs`,
      layer: 'backend',
      purpose: 'F14 ModuleManifest, permissions, menus/buttons (default disabled in production menus, no auto role grants), DI and EF registration callbacks',
      content: renderModuleFile(spec),
    },
    {
      relativePath: `${base}/Controllers/${entity.pluralName}Controller.cs`,
      layer: 'backend',
      purpose: 'Versioned REST controller (/api/v1/...) with [Authorize], [ModuleOwner], and [RequirePermission]',
      content: renderControllerFile(spec),
    },
    {
      relativePath: `${base}/Dtos/${entity.name}Dtos.cs`,
      layer: 'backend',
      purpose: 'Strongly-typed summary/detail DTOs and validated create/update/status requests',
      content: renderDtosFile(spec),
    },
    {
      relativePath: `${base}/Entities/${entity.name}.cs`,
      layer: 'backend',
      purpose: `Entity model implementing IVersionedEntity${entity.softDelete ? ' and ISoftDeletable' : ''}`,
      content: renderEntityFile(spec),
    },
    {
      relativePath: `${base}/Persistence/AppDbContext.${mod.namespace}.cs`,
      layer: 'backend',
      purpose: 'Partial AppDbContext DbSet extension (avoids editing shared Data/AppDbContext.cs)',
      content: renderDbContextPartialFile(spec),
    },
    {
      relativePath: `${base}/Persistence/${entity.name}Configuration.cs`,
      layer: 'backend',
      purpose: 'EF Core IEntityTypeConfiguration mapping, constraints, indexes, and SoftDelete filter',
      content: renderConfigurationFile(spec),
    },
    {
      relativePath: `${base}/Services/${entity.name}Scope.cs`,
      layer: 'backend',
      purpose: 'Per-operation data scope query filter using ApplyDataScope',
      content: renderScopeFile(spec),
    },
    {
      relativePath: `${base}/Services/${entity.name}Service.cs`,
      layer: 'backend',
      purpose: 'Scoped CRUD service with optimistic concurrency checks and transactional IAuditWriter staging',
      content: renderServiceFile(spec),
    },
  ];
}
