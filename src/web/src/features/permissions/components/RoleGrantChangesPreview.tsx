import { forwardRef } from 'react';
import { Alert } from 'antd';
import { useI18n } from '@/shared/i18n';

export interface RoleGrantChangesPreviewProps {
  changes: readonly string[];
}

/** Read-only summary of pending menu and data-scope changes. */
export const RoleGrantChangesPreview = forwardRef<HTMLUListElement, RoleGrantChangesPreviewProps>(
  ({ changes }, listRef) => {
    const { t } = useI18n();

    if (changes.length === 0) return null;

    return (
      <Alert
        type="info"
        showIcon
        title={t('permissions.changes', { count: changes.length })}
        description={
          <ul
            ref={listRef}
            tabIndex={-1}
            aria-label={t('permissions.changeDetails')}
            style={{
              margin: 0,
              paddingLeft: 18,
              maxHeight: 160,
              overflowY: 'auto',
              overflowWrap: 'anywhere',
            }}
          >
            {changes.map((change, index) => <li key={`${index}:${change}`}>{change}</li>)}
          </ul>
        }
      />
    );
  },
);

RoleGrantChangesPreview.displayName = 'RoleGrantChangesPreview';
