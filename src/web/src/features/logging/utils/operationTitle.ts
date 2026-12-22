/**
 * Resolves a localized operation title by its stable i18n `titleKey` (e.g. `op.users.create`),
 * falling back to the server-captured `localizedTitle` when no custom translation is defined.
 */
export function resolveOperationTitle(
  t: (key: string) => string,
  titleKey: string | null | undefined,
  fallbackTitle: string,
): string {
  if (!titleKey) return fallbackTitle;
  const fullKey = `logging.opTitle.${titleKey}`;
  const translated = t(fullKey);
  return translated === fullKey ? fallbackTitle : translated;
}
