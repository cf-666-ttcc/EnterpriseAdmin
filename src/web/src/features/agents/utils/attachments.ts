import type { AgentAttachmentMetaDto } from '../types';

export interface PreviewableAttachment extends AgentAttachmentMetaDto {
  sessionId?: string | null;
  localFile?: File;
  localPreviewUrl?: string;
}

const ALLOWED_EXTENSIONS = new Set([
  '.png',
  '.jpg',
  '.jpeg',
  '.txt',
  '.log',
  '.json',
]);

export function getFileExtension(fileName: string): string {
  const dot = fileName.lastIndexOf('.');
  return dot >= 0 ? fileName.slice(dot).toLowerCase() : '';
}

export function isAllowedAgentAttachmentFile(file: File): boolean {
  const ext = getFileExtension(file.name);
  if (ALLOWED_EXTENSIONS.has(ext)) return true;
  if (file.type === 'image/png' || file.type === 'image/jpeg') return true;
  return false;
}

export function isImageAttachment(att: {
  kind: string;
  contentType: string;
  fileName: string;
}): boolean {
  if (att.kind === 'image' || att.contentType.startsWith('image/')) return true;
  const ext = getFileExtension(att.fileName);
  return ext === '.png' || ext === '.jpg' || ext === '.jpeg';
}

export function formatAttachmentSize(bytes: number): string {
  if (bytes >= 1024 * 1024) return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
  if (bytes >= 1024) return `${(bytes / 1024).toFixed(1)} KB`;
  return `${bytes} B`;
}

export function getDocumentBadgeLabel(fileName: string): string {
  const ext = getFileExtension(fileName).replace('.', '').toUpperCase();
  return ext || 'FILE';
}

export function formatTextForPreview(
  fileName: string,
  contentType: string,
  raw: string,
): string {
  const isJson =
    getFileExtension(fileName) === '.json' || contentType.toLowerCase().includes('json');
  if (!isJson) return raw;
  try {
    return JSON.stringify(JSON.parse(raw), null, 2);
  } catch {
    return raw;
  }
}
