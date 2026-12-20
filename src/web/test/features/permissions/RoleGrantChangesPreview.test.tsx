import { createRef } from 'react';
import { render, screen } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import { RoleGrantChangesPreview } from '@/features/permissions/components/RoleGrantChangesPreview';

vi.mock('@/shared/i18n', () => ({
  useI18n: () => ({
    t: (key: string, params?: Record<string, string | number>) =>
      key === 'permissions.changes' ? `Pending changes: ${params?.count ?? 0}` : key,
  }),
}));

describe('RoleGrantChangesPreview', () => {
  it('renders the pending changes and exposes the detail list for footer navigation', () => {
    const listRef = createRef<HTMLUListElement>();
    render(
      <RoleGrantChangesPreview
        changes={['+ menu.users', '~ users.read · Department → Company']}
        ref={listRef}
      />,
    );

    expect(screen.getByText('Pending changes: 2')).toBeInTheDocument();
    expect(screen.getByText('+ menu.users')).toBeInTheDocument();
    expect(screen.getByText('~ users.read · Department → Company')).toBeInTheDocument();

    const list = screen.getByRole('list', { name: 'permissions.changeDetails' });
    listRef.current?.focus();
    expect(document.activeElement).toBe(list);
  });

  it('renders nothing when the draft matches the saved grants', () => {
    const { container } = render(<RoleGrantChangesPreview changes={[]} />);

    expect(container).toBeEmptyDOMElement();
  });
});
