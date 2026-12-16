import type { ReactNode } from 'react';
import { Icon, type IconName } from './Icon';

/** What a list shows when there is nothing in it yet: an icon, one line saying so and a short explanation. */
export function EmptyState({ icon, title, children }: { icon: IconName; title: string; children: ReactNode }) {
  return (
    <div className="empty-state">
      <span className="empty-icon">
        <Icon name={icon} size={26} />
      </span>
      <p className="empty-title">{title}</p>
      <p className="muted">{children}</p>
    </div>
  );
}
