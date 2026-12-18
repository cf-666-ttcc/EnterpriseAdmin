import fs from 'node:fs';
import path from 'node:path';
import {
  ALLOWED_MENU_ICONS,
  BUILTIN_PARENT_MENU_CODES,
  CSHARP_RESERVED_WORDS,
  DEFAULT_TEMPLATE_VERSION,
  FIELD_TYPES,
  RESERVED_API_RESOURCES,
  RESERVED_COMPONENT_KEYS,
  RESERVED_ERROR_PREFIXES,
  RESERVED_MODULE_KEYS,
  RESERVED_MODULE_NAMESPACES,
  RESERVED_ROUTES,
  RESERVED_SYSTEM_FIELD_NAMES,
  RESERVED_TABLE_NAMES,
  SQL_RESERVED_WORDS,
  SUPPORTED_DATA_SCOPE_MODES,
  SUPPORTED_EDITIONS,
  SUPPORTED_FIELD_TYPE_NAMES,
  SUPPORTED_TEMPLATE_VERSIONS,
  TS_JS_RESERVED_WORDS,
  WINDOWS_RESERVED_FILENAMES,
} from './constants.mjs';

const MODULE_KEY_RE = /^[a-z][a-z0-9]*(?:-[a-z0-9]+)*$/;
const PERMISSION_PREFIX_RE = /^[a-z][a-z0-9_]{1,31}$/;
const PASCAL_ID_RE = /^[A-Z][A-Za-z0-9]{1,48}$/;
const CAMEL_ID_RE = /^[a-z][A-Za-z0-9]{1,40}$/;
const KEBAB_SEGMENT_RE = /^[a-z][a-z0-9]*(?:-[a-z0-9]+)*$/;
const SNAKE_TABLE_RE = /^[a-z][a-z0-9_]{1,56}$/;
const UPPER_PREFIX_RE = /^[A-Z][A-Z0-9_]{1,32}$/;
const ROUTE_PATH_RE = /^\/[a-z][a-z0-9-]*(?:\/[a-z][a-z0-9-]*)*$/;
const COMPONENT_KEY_RE = /^[A-Z][A-Za-z0-9]{2,60}Page$/;
const MAX_FIELDS = 20;

export function toPascalCase(input) {
  return String(input)
    .split(/[-_\s]+/)
    .filter(Boolean)
    .map((part) => part.charAt(0).toUpperCase() + part.slice(1))
    .join('');
}

export function toCamelCase(input) {
  const pascal = toPascalCase(input);
  return pascal ? pascal.charAt(0).toLowerCase() + pascal.slice(1) : '';
}

export function toSnakeCase(input) {
  return String(input)
    .replace(/([a-z0-9])([A-Z])/g, '$1_$2')
    .replace(/[-\s]+/g, '_')
    .toLowerCase();
}

export function toUpperSnakeCase(input) {
  return toSnakeCase(input).toUpperCase();
}

function isPlainObject(value) {
  return value !== null && typeof value === 'object' && !Array.isArray(value);
}

function addIssue(issues, code, target, message) {
  issues.push({ code, target, message });
}

function isReservedKeyword(name) {
  const lower = String(name).toLowerCase();
  return (
    CSHARP_RESERVED_WORDS.has(lower)
    || TS_JS_RESERVED_WORDS.has(lower)
    || SQL_RESERVED_WORDS.has(lower)
  );
}

/**
 * Inspects the target workspace (read-only) for existing modules, routes, component keys,
 * permission prefixes, and directories to catch collisions with parallel or custom modules.
 */
function inspectTargetWorkspace(workspaceRoot) {
  const discovered = {
    backendNamespaces: new Set(),
    frontendFeatures: new Set(),
    moduleKeys: new Set(),
    routes: new Set(),
    componentKeys: new Set(),
    permissions: new Set(),
    menuCodes: new Set(),
  };

  const modulesDir = path.join(workspaceRoot, 'src', 'server', 'EnterpriseAdmin.Api', 'Modules');
  if (fs.existsSync(modulesDir) && fs.lstatSync(modulesDir).isDirectory()) {
    for (const entry of fs.readdirSync(modulesDir, { withFileTypes: true })) {
      if (entry.isDirectory()) {
        discovered.backendNamespaces.add(entry.name.toLowerCase());
      }
    }
    const stack = [modulesDir];
    while (stack.length > 0) {
      const dir = stack.pop();
      for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
        if (entry.isSymbolicLink()) continue;
        const full = path.join(dir, entry.name);
        if (entry.isDirectory()) {
          stack.push(full);
        } else if (entry.isFile() && entry.name.endsWith('Module.cs')) {
          const content = fs.readFileSync(full, 'utf8');
          for (const m of content.matchAll(/\bKey:\s*"([^"]+)"/g)) {
            discovered.moduleKeys.add(m[1].toLowerCase());
          }
          for (const m of content.matchAll(/new\("((?:menu|btn|dir)\.[^"]+)"/g)) {
            discovered.menuCodes.add(m[1].toLowerCase());
          }
          for (const m of content.matchAll(/"([a-z][a-z0-9_]*\.[a-z][a-z0-9_.]*)"/g)) {
            if (!m[1].startsWith('menu.') && !m[1].startsWith('btn.') && !m[1].startsWith('dir.')) {
              discovered.permissions.add(m[1].toLowerCase());
            }
          }
          for (const m of content.matchAll(/,\s*"(\/[a-z0-9-/:]+)"\s*,\s*"([A-Z][A-Za-z0-9]+)"/g)) {
            discovered.routes.add(m[1].toLowerCase());
            discovered.componentKeys.add(m[2].toLowerCase());
          }
        }
      }
    }
  }

  const featuresDir = path.join(workspaceRoot, 'src', 'web', 'src', 'features');
  if (fs.existsSync(featuresDir) && fs.lstatSync(featuresDir).isDirectory()) {
    for (const entry of fs.readdirSync(featuresDir, { withFileTypes: true })) {
      if (entry.isDirectory() && !entry.isSymbolicLink()) {
        discovered.frontendFeatures.add(entry.name.toLowerCase());
        const routesFile = path.join(featuresDir, entry.name, 'routes.ts');
        if (fs.existsSync(routesFile) && fs.lstatSync(routesFile).isFile()) {
          const content = fs.readFileSync(routesFile, 'utf8');
          for (const m of content.matchAll(/page\(\s*'([^']+)'\s*,\s*'([^']+)'/g)) {
            discovered.routes.add(m[1].toLowerCase());
            discovered.componentKeys.add(m[2].toLowerCase());
          }
        }
      }
    }
  }

  return discovered;
}

/**
 * Normalizes and validates a scaffold specification against all naming, security,
 * field-type, reserved-word, and target-workspace collision rules.
 */
export function validateAndNormalizeSpec(rawSpec, options = {}) {
  const issues = [];
  if (!isPlainObject(rawSpec)) {
    addIssue(issues, 'SPEC_INVALID', 'spec', 'Spec root must be a JSON object.');
    return { ok: false, issues, normalized: null };
  }

  const templateVersion = String(
    options.templateVersionOverride ?? rawSpec.templateVersion ?? DEFAULT_TEMPLATE_VERSION,
  ).trim();

  if (!SUPPORTED_TEMPLATE_VERSIONS.includes(templateVersion)) {
    addIssue(
      issues,
      'TEMPLATE_VERSION_UNSUPPORTED',
      'templateVersion',
      `Unsupported templateVersion "${templateVersion}". Supported versions: ${SUPPORTED_TEMPLATE_VERSIONS.join(', ')}.`,
    );
  }

  const rawModule = isPlainObject(rawSpec.module) ? rawSpec.module : {};
  const rawEntity = isPlainObject(rawSpec.entity) ? rawSpec.entity : {};
  const rawSecurity = isPlainObject(rawSpec.security) ? rawSpec.security : {};
  const rawDataScope = isPlainObject(rawSpec.dataScope) ? rawSpec.dataScope : {};
  const rawFields = Array.isArray(rawSpec.fields) ? rawSpec.fields : null;

  // Reject unsafe security overrides explicitly
  if (rawSecurity.allowAnonymous === true) {
    addIssue(
      issues,
      'SECURITY_ANONYMOUS_FORBIDDEN',
      'security.allowAnonymous',
      'Scaffold templates forbid anonymous access. Remove allowAnonymous or set it to false.',
    );
  }
  if (rawSecurity.defaultScope && String(rawSecurity.defaultScope).toLowerCase() === 'company') {
    addIssue(
      issues,
      'SECURITY_COMPANY_DEFAULT_FORBIDDEN',
      'security.defaultScope',
      'Scaffold templates forbid defaulting to Company-wide data scope.',
    );
  }
  if (Array.isArray(rawSecurity.autoGrantRoles) && rawSecurity.autoGrantRoles.length > 0) {
    addIssue(
      issues,
      'SECURITY_AUTOGANT_FORBIDDEN',
      'security.autoGrantRoles',
      'Scaffold templates forbid automatic role grants. Configure role permissions explicitly after review.',
    );
  }
  if (rawModule.enabledInProductionMenuByDefault === true) {
    addIssue(
      issues,
      'SECURITY_PROD_MENU_DEFAULT_FORBIDDEN',
      'module.enabledInProductionMenuByDefault',
      'Generated modules must default EnabledInProductionMenuByDefault to false until maintainer review.',
    );
  }

  // Data scope validation: department-and-owner is mandatory for scoped CRUD writes
  const dataScopeMode = String(rawDataScope.mode ?? 'department-and-owner').trim();
  if (!SUPPORTED_DATA_SCOPE_MODES.includes(dataScopeMode)) {
    addIssue(
      issues,
      'DATA_SCOPE_REQUIRED',
      'dataScope.mode',
      `Unsupported or missing dataScope.mode "${dataScopeMode}". Scoped CRUD writes require one of: ${SUPPORTED_DATA_SCOPE_MODES.join(', ')}.`,
    );
  }
  if (rawDataScope.departmentScoped === false) {
    addIssue(
      issues,
      'DATA_SCOPE_MAPPING_MISSING',
      'dataScope.departmentScoped',
      'Cannot generate scoped write operations without DepartmentId data scope mapping.',
    );
  }

  // Module identity
  const moduleKey = String(options.moduleKeyOverride ?? rawModule.key ?? '').trim();
  if (!moduleKey || moduleKey.length < 2 || moduleKey.length > 32 || !MODULE_KEY_RE.test(moduleKey)) {
    addIssue(
      issues,
      'MODULE_KEY_INVALID',
      'module.key',
      `Invalid module.key "${moduleKey}". Use lowercase letters, digits, and single hyphens (2-32 chars, e.g. "work-orders").`,
    );
  } else {
    if (RESERVED_MODULE_KEYS.has(moduleKey) || isReservedKeyword(moduleKey)) {
      addIssue(
        issues,
        'MODULE_KEY_RESERVED',
        'module.key',
        `module.key "${moduleKey}" collides with a reserved keyword or built-in module key.`,
      );
    }
  }

  const moduleNamespace = String(rawModule.namespace ?? toPascalCase(moduleKey)).trim();
  if (!moduleNamespace || !PASCAL_ID_RE.test(moduleNamespace)) {
    addIssue(
      issues,
      'MODULE_NAMESPACE_INVALID',
      'module.namespace',
      `Invalid module.namespace "${moduleNamespace}". Must be a valid PascalCase C# identifier.`,
    );
  } else if (RESERVED_MODULE_NAMESPACES.has(moduleNamespace) || isReservedKeyword(moduleNamespace)) {
    addIssue(
      issues,
      'MODULE_NAMESPACE_RESERVED',
      'module.namespace',
      `module.namespace "${moduleNamespace}" collides with a reserved keyword or built-in namespace.`,
    );
  }

  const edition = String(rawModule.edition ?? 'optional').trim();
  if (!SUPPORTED_EDITIONS.includes(edition)) {
    addIssue(
      issues,
      'EDITION_INVALID',
      'module.edition',
      `Invalid module.edition "${edition}". Expected one of: ${SUPPORTED_EDITIONS.join(', ')}.`,
    );
  }

  const permissionPrefix = String(
    rawModule.permissionPrefix ?? moduleKey.replaceAll('-', '_'),
  ).trim();
  if (!PERMISSION_PREFIX_RE.test(permissionPrefix)) {
    addIssue(
      issues,
      'PERMISSION_PREFIX_INVALID',
      'module.permissionPrefix',
      `Invalid module.permissionPrefix "${permissionPrefix}". Use lowercase letters, digits, and underscores (2-32 chars).`,
    );
  } else if (RESERVED_MODULE_KEYS.has(permissionPrefix.replaceAll('_', '-')) || RESERVED_MODULE_KEYS.has(permissionPrefix)) {
    addIssue(
      issues,
      'PERMISSION_PREFIX_RESERVED',
      'module.permissionPrefix',
      `module.permissionPrefix "${permissionPrefix}" collides with a built-in module permission namespace.`,
    );
  }

  const moduleDisplayName = String(rawModule.displayName ?? '').trim();
  if (!moduleDisplayName || moduleDisplayName.length > 60) {
    addIssue(
      issues,
      'MODULE_DISPLAY_NAME_INVALID',
      'module.displayName',
      'module.displayName (zh-CN) is required and must be at most 60 characters.',
    );
  }

  const moduleDisplayNameEn = String(rawModule.displayNameEn ?? moduleNamespace).trim();
  if (!moduleDisplayNameEn || moduleDisplayNameEn.length > 80) {
    addIssue(
      issues,
      'MODULE_DISPLAY_NAME_EN_INVALID',
      'module.displayNameEn',
      'module.displayNameEn (en-US) must be non-empty and at most 80 characters.',
    );
  }

  const routePath = String(rawModule.routePath ?? (moduleKey ? `/${moduleKey}` : '')).trim();
  if (!ROUTE_PATH_RE.test(routePath)) {
    addIssue(
      issues,
      'ROUTE_PATH_INVALID',
      'module.routePath',
      `Invalid module.routePath "${routePath}". Must be a safe lowercase internal path like "/work-orders".`,
    );
  } else if (RESERVED_ROUTES.has(routePath.toLowerCase())) {
    addIssue(
      issues,
      'ROUTE_PATH_COLLISION',
      'module.routePath',
      `module.routePath "${routePath}" collides with an existing built-in route.`,
    );
  }

  const menuIcon = String(rawModule.menuIcon ?? 'AppstoreOutlined').trim();
  if (!ALLOWED_MENU_ICONS.includes(menuIcon)) {
    addIssue(
      issues,
      'MENU_ICON_UNSUPPORTED',
      'module.menuIcon',
      `Unsupported module.menuIcon "${menuIcon}". Must exist in src/web/src/shared/utils/iconRegistry.tsx.`,
    );
  }

  const parentMenuCode = rawModule.parentMenuCode === undefined || rawModule.parentMenuCode === null || rawModule.parentMenuCode === ''
    ? null
    : String(rawModule.parentMenuCode).trim();
  if (parentMenuCode !== null && !BUILTIN_PARENT_MENU_CODES.includes(parentMenuCode)) {
    addIssue(
      issues,
      'PARENT_MENU_INVALID',
      'module.parentMenuCode',
      `Unknown parentMenuCode "${parentMenuCode}". Use null or one of: ${BUILTIN_PARENT_MENU_CODES.join(', ')}.`,
    );
  }

  const menuSortOrder = rawModule.menuSortOrder === undefined ? 90 : Number(rawModule.menuSortOrder);
  if (!Number.isInteger(menuSortOrder) || menuSortOrder < 1 || menuSortOrder > 9999) {
    addIssue(
      issues,
      'MENU_SORT_ORDER_INVALID',
      'module.menuSortOrder',
      'module.menuSortOrder must be an integer between 1 and 9999.',
    );
  }

  // Entity identity
  const entityName = String(options.entityNameOverride ?? rawEntity.name ?? '').trim();
  if (!entityName || !PASCAL_ID_RE.test(entityName)) {
    addIssue(
      issues,
      'ENTITY_NAME_INVALID',
      'entity.name',
      `Invalid entity.name "${entityName}". Must be a singular PascalCase identifier (e.g. "WorkOrder").`,
    );
  } else if (isReservedKeyword(entityName) || RESERVED_MODULE_NAMESPACES.has(entityName)) {
    addIssue(
      issues,
      'ENTITY_NAME_RESERVED',
      'entity.name',
      `entity.name "${entityName}" collides with a reserved keyword or built-in type/namespace.`,
    );
  }

  const entityPluralName = String(
    rawEntity.pluralName ?? (entityName.endsWith('s') ? `${entityName}Items` : `${entityName}s`),
  ).trim();
  if (!entityPluralName || !PASCAL_ID_RE.test(entityPluralName)) {
    addIssue(
      issues,
      'ENTITY_PLURAL_INVALID',
      'entity.pluralName',
      `Invalid entity.pluralName "${entityPluralName}". Must be a PascalCase identifier.`,
    );
  } else if (entityPluralName === entityName) {
    addIssue(
      issues,
      'ENTITY_PLURAL_SAME_AS_SINGULAR',
      'entity.pluralName',
      `entity.pluralName "${entityPluralName}" must differ from entity.name "${entityName}".`,
    );
  } else if (isReservedKeyword(entityPluralName)) {
    addIssue(
      issues,
      'ENTITY_PLURAL_RESERVED',
      'entity.pluralName',
      `entity.pluralName "${entityPluralName}" collides with a reserved keyword.`,
    );
  }

  const componentKey = String(rawModule.componentKey ?? `${entityName}ListPage`).trim();
  if (!COMPONENT_KEY_RE.test(componentKey)) {
    addIssue(
      issues,
      'COMPONENT_KEY_INVALID',
      'module.componentKey',
      `Invalid module.componentKey "${componentKey}". Must be PascalCase ending with "Page" (e.g. "WorkOrderListPage").`,
    );
  } else if (RESERVED_COMPONENT_KEYS.has(componentKey)) {
    addIssue(
      issues,
      'COMPONENT_KEY_COLLISION',
      'module.componentKey',
      `module.componentKey "${componentKey}" collides with an existing built-in componentKey.`,
    );
  }

  const apiResource = String(
    rawEntity.apiResource ?? (moduleKey || toSnakeCase(entityPluralName).replaceAll('_', '-')),
  ).trim();
  if (!KEBAB_SEGMENT_RE.test(apiResource) || apiResource.length > 48) {
    addIssue(
      issues,
      'API_RESOURCE_INVALID',
      'entity.apiResource',
      `Invalid entity.apiResource "${apiResource}". Must be lowercase kebab-case (max 48 chars).`,
    );
  } else if (RESERVED_API_RESOURCES.has(apiResource)) {
    addIssue(
      issues,
      'API_RESOURCE_COLLISION',
      'entity.apiResource',
      `entity.apiResource "${apiResource}" collides with an existing API route segment.`,
    );
  }

  const tableName = String(rawEntity.tableName ?? toSnakeCase(entityPluralName)).trim();
  if (!SNAKE_TABLE_RE.test(tableName)) {
    addIssue(
      issues,
      'TABLE_NAME_INVALID',
      'entity.tableName',
      `Invalid entity.tableName "${tableName}". Use lowercase snake_case (2-56 chars).`,
    );
  } else if (RESERVED_TABLE_NAMES.has(tableName) || SQL_RESERVED_WORDS.has(tableName)) {
    addIssue(
      issues,
      'TABLE_NAME_RESERVED',
      'entity.tableName',
      `entity.tableName "${tableName}" collides with a reserved SQL keyword or existing table.`,
    );
  }

  const errorPrefix = String(rawEntity.errorPrefix ?? toUpperSnakeCase(entityName)).trim();
  if (!UPPER_PREFIX_RE.test(errorPrefix)) {
    addIssue(
      issues,
      'ERROR_PREFIX_INVALID',
      'entity.errorPrefix',
      `Invalid entity.errorPrefix "${errorPrefix}". Use UPPER_SNAKE_CASE (2-32 chars).`,
    );
  } else if (RESERVED_ERROR_PREFIXES.has(errorPrefix)) {
    addIssue(
      issues,
      'ERROR_PREFIX_RESERVED',
      'entity.errorPrefix',
      `entity.errorPrefix "${errorPrefix}" collides with an existing module error prefix.`,
    );
  }

  const entityDisplayName = String(rawEntity.displayName ?? moduleDisplayName).trim();
  const entityDisplayNameEn = String(rawEntity.displayNameEn ?? entityName).trim();
  const softDelete = rawEntity.softDelete !== false;

  // Fields validation
  const normalizedFields = [];
  if (!rawFields || rawFields.length === 0) {
    addIssue(issues, 'FIELDS_EMPTY', 'fields', 'At least one business field must be declared in fields[].');
  } else if (rawFields.length > MAX_FIELDS) {
    addIssue(issues, 'FIELDS_TOO_MANY', 'fields', `At most ${MAX_FIELDS} business fields are supported per entity.`);
  } else {
    const seenLower = new Set();
    rawFields.forEach((field, index) => {
      const prefix = `fields[${index}]`;
      if (!isPlainObject(field)) {
        addIssue(issues, 'FIELD_INVALID', prefix, 'Each field entry must be an object.');
        return;
      }

      const name = String(field.name ?? '').trim();
      const type = String(field.type ?? '').trim();
      const label = String(field.label ?? '').trim();
      const labelEn = String(field.labelEn ?? toPascalCase(name)).trim();

      if (!CAMEL_ID_RE.test(name)) {
        addIssue(issues, 'FIELD_NAME_INVALID', `${prefix}.name`, `Invalid field name "${name}". Use camelCase (2-41 chars).`);
      } else {
        const lower = name.toLowerCase();
        if (seenLower.has(lower)) {
          addIssue(issues, 'FIELD_NAME_DUPLICATE', `${prefix}.name`, `Duplicate field name "${name}" (case-insensitive).`);
        }
        seenLower.add(lower);

        if (RESERVED_SYSTEM_FIELD_NAMES.has(lower)) {
          addIssue(
            issues,
            'FIELD_NAME_SYSTEM_COLLISION',
            `${prefix}.name`,
            `Field "${name}" collides with a system-managed entity/DTO property.`,
          );
        }
        if (isReservedKeyword(name)) {
          addIssue(
            issues,
            'FIELD_NAME_RESERVED',
            `${prefix}.name`,
            `Field "${name}" collides with a C#, TypeScript, or SQL reserved keyword.`,
          );
        }
      }

      const typeSpec = FIELD_TYPES[type];
      if (!typeSpec) {
        addIssue(
          issues,
          'FIELD_TYPE_UNSUPPORTED',
          `${prefix}.type`,
          `Unsupported field type "${type}" on "${name || prefix}". Supported types: ${SUPPORTED_FIELD_TYPE_NAMES.join(', ')}.`,
        );
        return;
      }

      if (!label || label.length > 50) {
        addIssue(issues, 'FIELD_LABEL_INVALID', `${prefix}.label`, `Field "${name}" requires a zh-CN label (1-50 chars).`);
      }
      if (!labelEn || labelEn.length > 60) {
        addIssue(issues, 'FIELD_LABEL_EN_INVALID', `${prefix}.labelEn`, `Field "${name}" requires an en-US label (1-60 chars).`);
      }

      const required = Boolean(field.required);
      const editable = field.editable !== false;
      const showInList = field.showInList !== undefined ? Boolean(field.showInList) : typeSpec.defaultShowInList;
      const searchable = Boolean(field.searchable);
      const sortable = Boolean(field.sortable);
      const unique = Boolean(field.unique);

      if (searchable && !typeSpec.allowSearchable) {
        addIssue(issues, 'FIELD_SEARCHABLE_UNSUPPORTED', `${prefix}.searchable`, `Field "${name}" of type "${type}" cannot be searchable.`);
      }
      if (sortable && !typeSpec.allowSortable) {
        addIssue(issues, 'FIELD_SORTABLE_UNSUPPORTED', `${prefix}.sortable`, `Field "${name}" of type "${type}" cannot be sortable.`);
      }
      if (unique && !typeSpec.allowUnique) {
        addIssue(issues, 'FIELD_UNIQUE_UNSUPPORTED', `${prefix}.unique`, `Field "${name}" of type "${type}" cannot be unique.`);
      }

      let maxLength = null;
      if (type === 'string' || type === 'text') {
        const rawMax = field.maxLength ?? typeSpec.defaultMaxLength;
        if (!Number.isInteger(rawMax) || rawMax < typeSpec.minMaxLength || rawMax > typeSpec.maxMaxLength) {
          addIssue(
            issues,
            'FIELD_MAXLENGTH_INVALID',
            `${prefix}.maxLength`,
            `Field "${name}" maxLength must be an integer between ${typeSpec.minMaxLength} and ${typeSpec.maxMaxLength}.`,
          );
        } else {
          maxLength = rawMax;
        }
      }

      let min = null;
      let max = null;
      if (typeSpec.allowMinMax) {
        if (field.min !== undefined && field.min !== null) {
          if (typeof field.min !== 'number' || !Number.isFinite(field.min)) {
            addIssue(issues, 'FIELD_MIN_INVALID', `${prefix}.min`, `Field "${name}" min must be a finite number.`);
          } else {
            min = field.min;
          }
        }
        if (field.max !== undefined && field.max !== null) {
          if (typeof field.max !== 'number' || !Number.isFinite(field.max)) {
            addIssue(issues, 'FIELD_MAX_INVALID', `${prefix}.max`, `Field "${name}" max must be a finite number.`);
          } else {
            max = field.max;
          }
        }
        if (min !== null && max !== null && min > max) {
          addIssue(issues, 'FIELD_RANGE_INVALID', `${prefix}`, `Field "${name}" min (${min}) cannot exceed max (${max}).`);
        }
      }

      normalizedFields.push({
        name,
        pascalName: toPascalCase(name),
        snakeName: toSnakeCase(name),
        type,
        typeSpec,
        label,
        labelEn,
        required,
        editable,
        showInList,
        searchable,
        sortable,
        unique,
        maxLength,
        min,
        max,
      });
    });

    if (normalizedFields.length > 0 && !normalizedFields.some((f) => f.editable)) {
      addIssue(issues, 'FIELDS_NO_EDITABLE', 'fields', 'At least one field must be editable.');
    }
    if (normalizedFields.length > 0 && !normalizedFields.some((f) => f.showInList)) {
      addIssue(issues, 'FIELDS_NO_LIST_COLUMN', 'fields', 'At least one field must have showInList=true.');
    }
  }

  // Audit metadata keys
  const rawAuditKeys = Array.isArray(rawSpec.auditMetadataKeys) ? rawSpec.auditMetadataKeys : null;
  const fieldNamesSet = new Set(normalizedFields.map((f) => f.name));
  const auditMetadataKeys = rawAuditKeys
    ? rawAuditKeys.map((k) => String(k).trim()).filter(Boolean)
    : normalizedFields.filter((f) => f.unique).map((f) => f.name);

  for (const key of auditMetadataKeys) {
    if (!fieldNamesSet.has(key)) {
      addIssue(
        issues,
        'AUDIT_METADATA_KEY_UNKNOWN',
        'auditMetadataKeys',
        `auditMetadataKeys entry "${key}" must reference a declared business field.`,
      );
    } else {
      const targetField = normalizedFields.find((f) => f.name === key);
      if (targetField && targetField.type === 'text') {
        addIssue(
          issues,
          'AUDIT_METADATA_TEXT_DISCOURAGED',
          'auditMetadataKeys',
          `auditMetadataKeys entry "${key}" is a free-text field; only short scalar identifiers should be whitelisted for audit metadata.`,
        );
      }
    }
  }

  // Workspace collision scan (if target directory already contains repo modules)
  if (options.workspaceRoot) {
    const discovered = inspectTargetWorkspace(options.workspaceRoot);
    if (moduleKey && discovered.moduleKeys.has(moduleKey.toLowerCase())) {
      addIssue(issues, 'WORKSPACE_MODULE_KEY_EXISTS', 'module.key', `Target workspace already declares module key "${moduleKey}".`);
    }
    if (moduleNamespace && discovered.backendNamespaces.has(moduleNamespace.toLowerCase())) {
      addIssue(issues, 'WORKSPACE_BACKEND_DIR_EXISTS', 'module.namespace', `Target workspace already contains backend module directory "${moduleNamespace}".`);
    }
    if (moduleKey && discovered.frontendFeatures.has(moduleKey.toLowerCase())) {
      addIssue(issues, 'WORKSPACE_FRONTEND_DIR_EXISTS', 'module.key', `Target workspace already contains frontend feature directory "${moduleKey}".`);
    }
    if (routePath && discovered.routes.has(routePath.toLowerCase())) {
      addIssue(issues, 'WORKSPACE_ROUTE_EXISTS', 'module.routePath', `Target workspace already registers route "${routePath}".`);
    }
    if (componentKey && discovered.componentKeys.has(componentKey.toLowerCase())) {
      addIssue(issues, 'WORKSPACE_COMPONENT_KEY_EXISTS', 'module.componentKey', `Target workspace already registers componentKey "${componentKey}".`);
    }
    if (permissionPrefix) {
      for (const perm of [`${permissionPrefix}.read`, `${permissionPrefix}.manage`]) {
        if (discovered.permissions.has(perm.toLowerCase())) {
          addIssue(issues, 'WORKSPACE_PERMISSION_EXISTS', 'module.permissionPrefix', `Target workspace already registers permission "${perm}".`);
        }
      }
      for (const code of [
        `menu.${permissionPrefix}`,
        `btn.${permissionPrefix}.create`,
        `btn.${permissionPrefix}.edit`,
        `btn.${permissionPrefix}.toggle`,
        ...(softDelete ? [`btn.${permissionPrefix}.delete`] : []),
      ]) {
        if (discovered.menuCodes.has(code.toLowerCase())) {
          addIssue(issues, 'WORKSPACE_MENU_CODE_EXISTS', 'module.permissionPrefix', `Target workspace already registers menu/button code "${code}".`);
        }
      }
    }
  }

  if (issues.length > 0) {
    return { ok: false, issues, normalized: null };
  }

  const permissions = {
    read: `${permissionPrefix}.read`,
    manage: `${permissionPrefix}.manage`,
  };

  const menus = {
    menuCode: `menu.${permissionPrefix}`,
    createButtonCode: `btn.${permissionPrefix}.create`,
    editButtonCode: `btn.${permissionPrefix}.edit`,
    toggleButtonCode: `btn.${permissionPrefix}.toggle`,
    deleteButtonCode: softDelete ? `btn.${permissionPrefix}.delete` : null,
  };

  return {
    ok: true,
    issues: [],
    normalized: {
      templateVersion,
      module: {
        key: moduleKey,
        camelKey: toCamelCase(moduleKey),
        namespace: moduleNamespace,
        permissionPrefix,
        edition,
        displayName: moduleDisplayName,
        displayNameEn: moduleDisplayNameEn,
        routePath,
        componentKey,
        menuIcon,
        parentMenuCode,
        menuSortOrder,
        enabledInProductionMenuByDefault: false,
      },
      entity: {
        name: entityName,
        camelName: toCamelCase(entityName),
        pluralName: entityPluralName,
        camelPluralName: toCamelCase(entityPluralName),
        apiResource,
        apiBasePath: `/api/v1/${apiResource}`,
        tableName,
        errorPrefix,
        displayName: entityDisplayName,
        displayNameEn: entityDisplayNameEn,
        softDelete,
      },
      dataScope: {
        mode: dataScopeMode,
        departmentScoped: true,
      },
      permissions,
      menus,
      fields: normalizedFields,
      auditMetadataKeys: [...new Set(auditMetadataKeys)].sort(),
    },
  };
}

/**
 * Resolves and validates the target workspace root directory without allowing broken symlinks.
 */
export function resolveTargetWorkspace(targetDirArg) {
  const issues = [];
  if (!targetDirArg || typeof targetDirArg !== 'string' || !targetDirArg.trim()) {
    addIssue(issues, 'TARGET_INVALID', 'target', 'Target workspace directory must be a non-empty path.');
    return { ok: false, issues, workspaceRoot: null };
  }
  if (targetDirArg.includes('\0')) {
    addIssue(issues, 'TARGET_NUL_BYTE', 'target', 'Target workspace path must not contain NUL bytes.');
    return { ok: false, issues, workspaceRoot: null };
  }

  const resolved = path.resolve(targetDirArg);
  if (!fs.existsSync(resolved)) {
    addIssue(issues, 'TARGET_NOT_FOUND', 'target', 'Target workspace directory does not exist.');
    return { ok: false, issues, workspaceRoot: null };
  }

  const stat = fs.lstatSync(resolved);
  if (stat.isSymbolicLink()) {
    addIssue(issues, 'TARGET_IS_SYMLINK', 'target', 'Target workspace root cannot be a symbolic link.');
    return { ok: false, issues, workspaceRoot: null };
  }
  if (!stat.isDirectory()) {
    addIssue(issues, 'TARGET_NOT_DIRECTORY', 'target', 'Target workspace path must be a directory.');
    return { ok: false, issues, workspaceRoot: null };
  }

  const canonical = fs.realpathSync(resolved);
  return { ok: true, issues: [], workspaceRoot: canonical };
}

function isInsideRoot(canonicalRoot, candidatePath) {
  const rel = path.relative(canonicalRoot, candidatePath);
  if (!rel) return false;
  if (rel === '..' || rel.startsWith(`..${path.sep}`) || path.isAbsolute(rel)) {
    return false;
  }
  return true;
}

/**
 * Preflights EVERY planned file path before any write occurs:
 * - Rejects absolute paths, path traversal, NUL bytes, backslashes, and Windows reserved device names
 * - Rejects escaping workspaceRoot directly or via ANY symlink/junction along ancestor segments
 * - Rejects duplicate paths in the batch (case-insensitive)
 * - Rejects colliding with or overwriting any existing file or directory
 */
export function preflightPlannedFiles(workspaceRoot, plannedFiles) {
  const issues = [];
  const seenNormalized = new Map();

  for (const file of plannedFiles) {
    const relPath = file.relativePath;
    if (typeof relPath !== 'string' || !relPath.trim()) {
      addIssue(issues, 'PATH_EMPTY', '<empty>', 'Planned file has an empty relative path.');
      continue;
    }
    if (relPath.includes('\0') || relPath.includes('\\')) {
      addIssue(issues, 'PATH_INVALID_CHAR', relPath, `Planned path "${relPath}" contains forbidden characters.`);
      continue;
    }
    if (path.isAbsolute(relPath) || /^[A-Za-z]:/.test(relPath)) {
      addIssue(issues, 'PATH_ABSOLUTE_FORBIDDEN', relPath, `Planned path "${relPath}" must be workspace-relative.`);
      continue;
    }

    const segments = relPath.split('/');
    let segmentBad = false;
    for (const seg of segments) {
      if (!seg || seg === '.' || seg === '..') {
        addIssue(issues, 'PATH_TRAVERSAL_FORBIDDEN', relPath, `Planned path "${relPath}" contains invalid traversal segment.`);
        segmentBad = true;
        break;
      }
      const baseName = seg.split('.')[0].toLowerCase();
      if (WINDOWS_RESERVED_FILENAMES.has(baseName)) {
        addIssue(issues, 'PATH_RESERVED_DEVICE_NAME', relPath, `Planned path "${relPath}" uses reserved Windows device name "${seg}".`);
        segmentBad = true;
        break;
      }
    }
    if (segmentBad) continue;

    const normalizedKey = segments.join('/').toLowerCase();
    if (seenNormalized.has(normalizedKey)) {
      addIssue(
        issues,
        'PATH_DUPLICATE_IN_BATCH',
        relPath,
        `Planned path "${relPath}" collides with "${seenNormalized.get(normalizedKey)}" in the same batch.`,
      );
      continue;
    }
    seenNormalized.set(normalizedKey, relPath);

    const targetFullPath = path.resolve(workspaceRoot, ...segments);
    if (!isInsideRoot(workspaceRoot, targetFullPath)) {
      addIssue(issues, 'PATH_OUTSIDE_WORKSPACE', relPath, `Planned path "${relPath}" resolves outside target workspace.`);
      continue;
    }

    // Walk every existing path segment from workspaceRoot downward to block symlinks/junctions
    let cursor = workspaceRoot;
    let symlinkBlocked = false;
    for (let i = 0; i < segments.length; i++) {
      const seg = segments[i];
      cursor = path.join(cursor, seg);
      if (!fs.existsSync(cursor)) {
        // Also verify case-insensitive siblings inside existing parent directory
        const parentDir = path.dirname(cursor);
        if (fs.existsSync(parentDir)) {
          const parentStat = fs.lstatSync(parentDir);
          if (parentStat.isDirectory()) {
            const entries = fs.readdirSync(parentDir);
            const caseCollision = entries.find((e) => e.toLowerCase() === seg.toLowerCase() && e !== seg);
            if (caseCollision && i === segments.length - 1) {
              addIssue(
                issues,
                'FILE_CASE_COLLISION',
                relPath,
                `Planned file "${relPath}" collides case-insensitively with existing entry "${caseCollision}".`,
              );
              symlinkBlocked = true;
            }
          }
        }
        break;
      }

      const st = fs.lstatSync(cursor);
      if (st.isSymbolicLink()) {
        addIssue(
          issues,
          'PATH_SYMLINK_FORBIDDEN',
          relPath,
          `Refusing to traverse or write through symbolic link at "${segments.slice(0, i + 1).join('/')}".`,
        );
        symlinkBlocked = true;
        break;
      }

      const realCursor = fs.realpathSync(cursor);
      if (!isInsideRoot(workspaceRoot, realCursor)) {
        addIssue(
          issues,
          'PATH_REALPATH_ESCAPE',
          relPath,
          `Existing ancestor "${segments.slice(0, i + 1).join('/')}" resolves outside target workspace.`,
        );
        symlinkBlocked = true;
        break;
      }

      const isFinal = i === segments.length - 1;
      if (!isFinal && !st.isDirectory()) {
        addIssue(
          issues,
          'PATH_ANCESTOR_NOT_DIRECTORY',
          relPath,
          `Ancestor "${segments.slice(0, i + 1).join('/')}" exists and is not a directory.`,
        );
        symlinkBlocked = true;
        break;
      }
      if (isFinal) {
        addIssue(
          issues,
          'FILE_ALREADY_EXISTS',
          relPath,
          `Target file "${relPath}" already exists. Refusing to overwrite existing files.`,
        );
        symlinkBlocked = true;
        break;
      }
    }

    if (symlinkBlocked) continue;
  }

  return { ok: issues.length === 0, issues };
}
