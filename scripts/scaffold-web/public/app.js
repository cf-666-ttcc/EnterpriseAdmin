const $ = (selector, root = document) => root.querySelector(selector);
const $$ = (selector, root = document) => [...root.querySelectorAll(selector)];
const FIELD_TYPES = ['string', 'text', 'int', 'decimal', 'bool', 'date', 'datetime'];
let metadata;
let lastPreview = null;
let toastTimer;

function toPascal(value) {
  return String(value).split(/[-_\s]+/).filter(Boolean).map((part) => part[0].toUpperCase() + part.slice(1)).join('');
}

function toSnake(value) {
  return String(value).replace(/([a-z0-9])([A-Z])/g, '$1_$2').replace(/[-\s]+/g, '_').toLowerCase();
}

function setDerived(selector, value) {
  const input = $(selector);
  if (input && input.dataset.manual !== 'true') input.value = value;
}

function deriveModuleValues() {
  const key = $('#moduleKey').value.trim();
  const pascal = toPascal(key);
  setDerived('#moduleNamespace', pascal);
  setDerived('#permissionPrefix', key.replaceAll('-', '_'));
  setDerived('#routePath', key ? `/${key}` : '');
  setDerived('#apiResource', key);
}

function deriveEntityValues() {
  const entity = $('#entityName').value.trim();
  const pascal = toPascal(entity);
  const plural = entity ? (entity.endsWith('s') ? `${entity}Items` : `${entity}s`) : '';
  setDerived('#entityPluralName', plural);
  setDerived('#componentKey', entity ? `${entity}ListPage` : '');
  setDerived('#errorPrefix', toSnake(entity).toUpperCase());
}

function deriveTableValue() {
  setDerived('#tableName', toSnake($('#entityPluralName').value.trim()));
}

function onManualEdit(event) {
  if (event.target.matches('[data-derived]')) event.target.dataset.manual = 'true';
  invalidatePreview();
}

function invalidatePreview() {
  if (!lastPreview) return;
  lastPreview = null;
  $('#previewResults').hidden = true;
  $('#generateArea').hidden = true;
  $('#emptyPreview').hidden = false;
  setPreviewStatus('内容已修改，请重新预览', '');
}

function setPreviewStatus(label, state) {
  const status = $('#previewStatus');
  status.className = `preview-status${state ? ` ${state}` : ''}`;
  status.innerHTML = '<i></i>';
  status.append(document.createTextNode(label));
}

function showToast(message, isError = false) {
  const toast = $('#toast');
  toast.textContent = message;
  toast.className = `toast visible${isError ? ' error' : ''}`;
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => { toast.className = 'toast'; }, 2600);
}

function createControl(tag, className, text) {
  const element = document.createElement(tag);
  if (className) element.className = className;
  if (text !== undefined) element.textContent = text;
  return element;
}

function createTextInput(value, placeholder, ariaLabel, onChange) {
  const input = document.createElement('input');
  input.type = 'text';
  input.value = value ?? '';
  input.placeholder = placeholder;
  input.setAttribute('aria-label', ariaLabel);
  input.addEventListener('input', onChange);
  return input;
}

function createCheckbox(labelText, checked, disabled, onChange) {
  const label = createControl('label', 'check-option');
  const input = document.createElement('input');
  input.type = 'checkbox';
  input.checked = Boolean(checked);
  input.disabled = Boolean(disabled);
  input.addEventListener('change', onChange);
  label.append(input, document.createTextNode(labelText));
  return { label, input };
}

function fieldTypeCapabilities(type) {
  return {
    searchable: ['string', 'text'].includes(type),
    sortable: ['string', 'int', 'decimal', 'date', 'datetime'].includes(type),
    unique: ['string', 'int'].includes(type),
    range: ['int', 'decimal'].includes(type),
    maxLength: ['string', 'text'].includes(type),
  };
}

function createFieldRow(initial = {}) {
  const row = createControl('div', 'field-row');
  const main = createControl('div', 'field-main');
  const fieldControls = [];

  const identityControl = createControl('div', 'field-control');
  const nameInput = createTextInput(initial.name ?? '', 'contractCode', '字段标识', invalidatePreview);
  identityControl.append(nameInput);
  const typeSelect = document.createElement('select');
  typeSelect.setAttribute('aria-label', '字段类型');
  for (const type of FIELD_TYPES) {
    const option = document.createElement('option');
    option.value = type;
    option.textContent = type;
    typeSelect.append(option);
  }
  typeSelect.value = initial.type ?? 'string';
  identityControl.append(typeSelect);
  fieldControls.push(identityControl);

  const labelsControl = createControl('div', 'field-control');
  const labelInput = createTextInput(initial.label ?? '', '合同编号', '字段中文名称', invalidatePreview);
  labelsControl.append(labelInput);
  const labelEnInput = createTextInput(initial.labelEn ?? '', 'Contract Code', '字段英文名称', invalidatePreview);
  labelsControl.append(labelEnInput);
  fieldControls.push(labelsControl);

  const propertiesControl = createControl('div', 'field-control');
  const options = createControl('div', 'field-options');
  const propertyState = {
    required: Boolean(initial.required),
    editable: initial.editable !== false,
    showInList: initial.showInList !== false,
    searchable: Boolean(initial.searchable),
    sortable: Boolean(initial.sortable),
    unique: Boolean(initial.unique),
  };
  const propertyInputs = {};
  for (const [key, label] of [['required', '必填'], ['editable', '可编辑'], ['showInList', '列表'], ['searchable', '搜索'], ['sortable', '排序'], ['unique', '唯一']]) {
    const { label: optionLabel, input } = createCheckbox(label, propertyState[key], false, () => {
      propertyState[key] = input.checked;
      invalidatePreview();
    });
    options.append(optionLabel);
    propertyInputs[key] = input;
  }
  propertiesControl.append(options);
  fieldControls.push(propertiesControl);

  const removeButton = createControl('button', 'remove-field', '×');
  removeButton.type = 'button';
  removeButton.title = '移除此字段';
  removeButton.setAttribute('aria-label', '移除此字段');
  removeButton.addEventListener('click', () => {
    row.remove();
    updateFieldCount();
    invalidatePreview();
  });
  fieldControls.push(removeButton);
  main.append(...fieldControls);
  row.append(main);

  const advanced = document.createElement('details');
  advanced.className = 'field-advanced';
  const summary = createControl('summary', '', '更多约束');
  advanced.append(summary);
  const maxLengthWrap = createControl('label', 'advanced-input', '最大长度');
  const maxLengthInput = document.createElement('input');
  maxLengthInput.type = 'number';
  maxLengthInput.min = '1';
  maxLengthInput.max = typeSelect.value === 'text' ? '4000' : '2000';
  maxLengthInput.value = initial.maxLength ?? (typeSelect.value === 'text' ? 500 : 100);
  maxLengthInput.setAttribute('aria-label', '最大长度');
  maxLengthInput.addEventListener('input', invalidatePreview);
  maxLengthWrap.append(maxLengthInput);
  advanced.append(maxLengthWrap);
  const minWrap = createControl('label', 'advanced-input', '最小值');
  const minInput = document.createElement('input');
  minInput.type = 'number';
  minInput.step = 'any';
  minInput.value = initial.min ?? '';
  minInput.setAttribute('aria-label', '最小值');
  minInput.addEventListener('input', invalidatePreview);
  minWrap.append(minInput);
  advanced.append(minWrap);
  const maxWrap = createControl('label', 'advanced-input', '最大值');
  const maxInput = document.createElement('input');
  maxInput.type = 'number';
  maxInput.step = 'any';
  maxInput.value = initial.max ?? '';
  maxInput.setAttribute('aria-label', '最大值');
  maxInput.addEventListener('input', invalidatePreview);
  maxWrap.append(maxInput);
  advanced.append(maxWrap);
  row.append(advanced);

  function syncCapabilities() {
    const caps = fieldTypeCapabilities(typeSelect.value);
    propertyInputs.searchable.disabled = !caps.searchable;
    propertyInputs.sortable.disabled = !caps.sortable;
    propertyInputs.unique.disabled = !caps.unique;
    if (!caps.searchable) propertyInputs.searchable.checked = false;
    if (!caps.sortable) propertyInputs.sortable.checked = false;
    if (!caps.unique) propertyInputs.unique.checked = false;
    maxLengthWrap.hidden = !caps.maxLength;
    minWrap.hidden = !caps.range;
    maxWrap.hidden = !caps.range;
    maxLengthInput.max = typeSelect.value === 'text' ? '4000' : '2000';
    maxLengthInput.value = typeSelect.value === 'text' ? (initial.maxLength ?? 500) : (initial.maxLength ?? 100);
  }

  typeSelect.addEventListener('change', () => {
    syncCapabilities();
    invalidatePreview();
  });
  syncCapabilities();
  $('#fieldRows').append(row);
  updateFieldCount();
  return row;
}

function updateFieldCount() {
  const count = $$('.field-row', $('#fieldRows')).length;
  $('#fieldCount').textContent = `${count} / 20`;
  $('#addField').disabled = count >= 20;
}

function readFields() {
  return $$('.field-row', $('#fieldRows')).map((row) => {
    const inputs = $$('input', row);
    const textInputs = inputs.filter((input) => input.type === 'text');
    const name = textInputs[0]?.value.trim() ?? '';
    const type = $('select', row).value;
    const labels = textInputs.slice(1);
    const checkboxes = $$('input[type="checkbox"]', row);
    const field = {
      name,
      type,
      label: labels[0]?.value.trim() ?? '',
      labelEn: labels[1]?.value.trim() ?? '',
      required: checkboxes[0]?.checked ?? false,
      editable: checkboxes[1]?.checked ?? true,
      showInList: checkboxes[2]?.checked ?? true,
      searchable: checkboxes[3]?.checked ?? false,
      sortable: checkboxes[4]?.checked ?? false,
      unique: checkboxes[5]?.checked ?? false,
    };
    const numbers = $$('input[type="number"]', row);
    if (['string', 'text'].includes(type)) field.maxLength = Number(numbers[0]?.value || (type === 'text' ? 500 : 100));
    if (['int', 'decimal'].includes(type)) {
      if (numbers[1]?.value !== '') field.min = Number(numbers[1].value);
      if (numbers[2]?.value !== '') field.max = Number(numbers[2].value);
    }
    return field;
  });
}

function readSpec() {
  const configuredAuditKeys = $('#auditMetadataKeys').value.trim();
  const auditMetadataKeys = configuredAuditKeys
    ? configuredAuditKeys.split(',').map((key) => key.trim()).filter(Boolean)
    : readFields().filter((field) => field.unique).map((field) => field.name);
  return {
    templateVersion: metadata?.templateVersions?.[0] ?? '1.0.0',
    module: {
      key: $('#moduleKey').value.trim(),
      namespace: $('#moduleNamespace').value.trim(),
      permissionPrefix: $('#permissionPrefix').value.trim(),
      edition: $('#edition').value,
      displayName: $('#moduleDisplayName').value.trim(),
      displayNameEn: $('#moduleDisplayNameEn').value.trim(),
      routePath: $('#routePath').value.trim(),
      componentKey: $('#componentKey').value.trim(),
      menuIcon: $('#menuIcon').value,
      parentMenuCode: $('#parentMenuCode').value || null,
      menuSortOrder: Number($('#menuSortOrder').value || 90),
    },
    entity: {
      name: $('#entityName').value.trim(),
      pluralName: $('#entityPluralName').value.trim(),
      apiResource: $('#apiResource').value.trim(),
      tableName: $('#tableName').value.trim(),
      errorPrefix: $('#errorPrefix').value.trim(),
      displayName: $('#entityDisplayName').value.trim(),
      displayNameEn: $('#entityDisplayNameEn').value.trim(),
      softDelete: $('#softDelete').checked,
    },
    dataScope: { mode: 'department-and-owner', departmentScoped: true },
    fields: readFields(),
    auditMetadataKeys,
  };
}

function appendList(parent, values, className = 'compact-list') {
  const list = createControl('ul', className);
  for (const value of values) list.append(createControl('li', '', value));
  parent.append(list);
}

function addResultSection(parent, title) {
  const section = createControl('section', 'result-section');
  section.append(createControl('h4', '', title));
  parent.append(section);
  return section;
}

function renderIssues(parent, issues) {
  const section = addResultSection(parent, '需要修正');
  const list = createControl('ul', 'issue-list');
  for (const issue of issues ?? []) {
    const item = createControl('li');
    item.append(createControl('strong', '', `${issue.code ?? 'ERROR'} · ${issue.target ?? 'spec'}`));
    item.append(createControl('span', '', issue.message ?? '描述未通过校验。'));
    list.append(item);
  }
  section.append(list);
}

function renderRegistrations(parent, registrations = []) {
  const section = addResultSection(parent, `共享文件接入参考 · ${registrations.length}`);
  const details = createControl('details', 'registration-details');
  details.append(createControl('summary', '', '展开人工登记清单与补丁预览'));
  for (const registration of registrations) {
    const entry = createControl('div');
    entry.append(createControl('strong', '', `${registration.file} · ${registration.category}`));
    entry.append(createControl('p', '', registration.summary));
    if (registration.patchPreview) {
      const patch = createControl('details');
      const patchSummary = createControl('summary', '', '查看建议补丁');
      const pre = createControl('pre', '', registration.patchPreview);
      patch.append(patchSummary, pre);
      entry.append(patch);
    }
    details.append(entry);
  }
  section.append(details);
}

function renderReport(report, action) {
  lastPreview = report?.ok && action !== 'generate' ? report : null;
  $('#emptyPreview').hidden = true;
  $('#previewResults').hidden = false;
  $('#previewResults').replaceChildren();
  $('#generateArea').hidden = true;

  const isSuccess = Boolean(report?.ok);
  if (!isSuccess) {
    setPreviewStatus('校验未通过', 'error');
    const summary = createControl('div', 'result-summary failed');
    summary.append(createControl('strong', '', '描述或目标工作区需要调整'));
    summary.append(createControl('p', '', '请根据下面的错误定位字段，修改后重新预览。脚手架尚未写入任何文件。'));
    $('#previewResults').append(summary);
    renderIssues($('#previewResults'), report?.issues ?? [{ message: report?.error ?? '无法完成校验。' }]);
    return;
  }

  if (action === 'generate' && report.mode === 'applied') {
    setPreviewStatus('生成完成', 'success');
  } else {
    setPreviewStatus('预检通过', 'success');
  }

  const summary = createControl('div', 'result-summary');
  summary.append(createControl('strong', '', action === 'generate' ? `已创建 ${report.writtenFiles?.length ?? 0} 个文件` : `${report.plannedFiles?.length ?? 0} 个文件准备就绪`));
  summary.append(createControl('p', '', `${report.module?.key ?? ''} · ${report.entity?.name ?? ''} · ${report.edition ?? ''} · 目标：${$('#targetPath').value.trim()}`));
  $('#previewResults').append(summary);

  const filesSection = addResultSection($('#previewResults'), action === 'generate' ? '已创建文件' : '计划创建文件');
  const files = createControl('ul', 'file-list');
  const filePaths = action === 'generate' && report.writtenFiles?.length
    ? report.writtenFiles
    : (report.plannedFiles ?? []).map((file) => file.relativePath);
  for (const filePath of filePaths) files.append(createControl('li', '', filePath));
  filesSection.append(files);

  if (action !== 'generate') {
    const permissionSection = addResultSection($('#previewResults'), '权限与菜单 · 默认关闭');
    const permissionCodes = (report.registration?.permissions ?? []).map((permission) => permission.code);
    appendList(permissionSection, permissionCodes);
    renderRegistrations($('#previewResults'), report.registration?.manualRegistrations ?? []);
    const migrationSection = addResultSection($('#previewResults'), '迁移参考 · 不会自动执行');
    appendList(migrationSection, report.registration?.migrationGuidance?.commandsAfterReview ?? []);
  }

  const canGenerate = action !== 'generate';
  $('#generateArea').hidden = !canGenerate;
  $('#generateButton').disabled = !canGenerate;
}

async function callScaffold(action, confirmed = false) {
  const response = await fetch('/api/scaffold', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ action, spec: readSpec(), target: $('#targetPath').value.trim(), confirmed }),
  });
  const payload = await response.json();
  if (!response.ok) throw new Error(payload.error ?? `请求失败 (${response.status})`);
  return payload.report;
}

async function runPreview() {
  const button = $('#previewButton');
  button.disabled = true;
  button.querySelector('.button-icon').textContent = '…';
  setPreviewStatus('正在校验…', '');
  try {
    renderReport(await callScaffold('preview'), 'preview');
  } catch (error) {
    lastPreview = null;
    $('#emptyPreview').hidden = true;
    $('#previewResults').hidden = false;
    $('#previewResults').replaceChildren();
    setPreviewStatus('工具请求失败', 'error');
    renderIssues($('#previewResults'), [{ code: 'LOCAL_TOOL_ERROR', target: 'web', message: error.message }]);
  } finally {
    button.disabled = false;
    button.querySelector('.button-icon').textContent = '⌕';
  }
}

async function runGenerate() {
  if (!lastPreview?.ok) return;
  const target = $('#targetPath').value.trim();
  const count = lastPreview.plannedFiles?.length ?? 0;
  const confirmed = window.confirm(`将向以下工作区新建 ${count} 个文件：\n\n${target}\n\n现有文件不会被覆盖。继续生成吗？`);
  if (!confirmed) return;

  const button = $('#generateButton');
  button.disabled = true;
  button.textContent = '正在生成…';
  setPreviewStatus('正在写入文件…', '');
  try {
    const report = await callScaffold('generate', true);
    renderReport(report, 'generate');
    if (report.ok) showToast(`已生成 ${report.writtenFiles?.length ?? 0} 个文件`);
    else showToast('生成未完成，请查看错误清单', true);
  } catch (error) {
    setPreviewStatus('生成失败', 'error');
    showToast(error.message, true);
    button.disabled = false;
    button.innerHTML = '<span>✓</span> 确认生成文件';
  }
}

function loadExample() {
  const values = {
    moduleKey: 'quality-checks', moduleNamespace: 'QualityChecks', permissionPrefix: 'quality_checks', edition: 'optional',
    moduleDisplayName: '质量巡检', moduleDisplayNameEn: 'Quality Checks', routePath: '/quality-checks', componentKey: 'QualityCheckListPage',
    menuIcon: 'AuditOutlined', parentMenuCode: 'dir.organization', menuSortOrder: '92', entityName: 'QualityCheck', entityPluralName: 'QualityChecks',
    entityDisplayName: '巡检记录', entityDisplayNameEn: 'Quality Check', apiResource: 'quality-checks', tableName: 'quality_checks', errorPrefix: 'QUALITY_CHECK',
  };
  for (const [id, value] of Object.entries(values)) {
    const input = $(`#${id}`);
    if (input) {
      input.value = value;
      delete input.dataset.manual;
    }
  }
  $('#softDelete').checked = true;
  $('#fieldRows').replaceChildren();
  createFieldRow({ name: 'checkCode', type: 'string', label: '巡检编号', labelEn: 'Check Code', required: true, editable: false, showInList: true, searchable: true, sortable: true, unique: true, maxLength: 40 });
  createFieldRow({ name: 'description', type: 'text', label: '巡检说明', labelEn: 'Description', required: false, editable: true, showInList: false, searchable: true, maxLength: 500 });
  createFieldRow({ name: 'checkedAt', type: 'datetime', label: '巡检时间', labelEn: 'Checked At', required: true, editable: true, showInList: true, sortable: true });
  invalidatePreview();
  showToast('已填入质量巡检演示描述');
}

async function exportSpec() {
  const spec = JSON.stringify(readSpec(), null, 2);
  try {
    await navigator.clipboard.writeText(spec);
    showToast('描述 JSON 已复制');
  } catch {
    const temporary = document.createElement('textarea');
    temporary.value = spec;
    document.body.append(temporary);
    temporary.select();
    const copied = document.execCommand('copy');
    temporary.remove();
    showToast(copied ? '描述 JSON 已复制' : '浏览器拒绝访问剪贴板', !copied);
  }
}

async function initialize() {
  try {
    const response = await fetch('/api/metadata');
    if (!response.ok) throw new Error('读取本地工具配置失败。');
    metadata = await response.json();
    $('#targetPath').value = metadata.workspaceRoot;
    $('#workspace-hint').textContent = '文件将按原 CLI 规则预检后写入';
    $('#menuIcon').replaceChildren();
    for (const icon of metadata.menuIcons) {
      const option = document.createElement('option');
      option.value = icon;
      option.textContent = icon;
      $('#menuIcon').append(option);
    }
    $('#menuIcon').value = 'AppstoreOutlined';
    for (const code of metadata.parentMenuCodes) {
      const option = document.createElement('option');
      option.value = code;
      option.textContent = code;
      $('#parentMenuCode').append(option);
    }
    createFieldRow();
  } catch (error) {
    $('#workspace-hint').textContent = error.message;
    showToast(error.message, true);
  }

  $('#moduleKey').addEventListener('input', () => { deriveModuleValues(); invalidatePreview(); });
  $('#entityName').addEventListener('input', () => { deriveEntityValues(); deriveTableValue(); invalidatePreview(); });
  $('#entityPluralName').addEventListener('input', (event) => {
    event.target.dataset.manual = 'true';
    deriveTableValue();
    invalidatePreview();
  });
  $$('.form-column input, .form-column select').forEach((input) => {
    if (!['moduleKey', 'entityName', 'entityPluralName'].includes(input.id)) input.addEventListener('input', onManualEdit);
    input.addEventListener('change', invalidatePreview);
  });
  $('#targetPath').addEventListener('input', invalidatePreview);
  $('#previewButton').addEventListener('click', runPreview);
  $('#generateButton').addEventListener('click', runGenerate);
  $('#addField').addEventListener('click', () => {
    if ($$('.field-row', $('#fieldRows')).length >= 20) return;
    createFieldRow();
    invalidatePreview();
  });
  $('#fillExample').addEventListener('click', loadExample);
  $('#exportSpec').addEventListener('click', exportSpec);
}

initialize();
