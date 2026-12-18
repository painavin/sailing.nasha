/*
 * Module Name
 *
 *      MapErrorBoundary.tsx
 *
 * Abstract
 *
 *      Catches a map that cannot start (no WebGL, a blocked worker) so the rest
 *      of the cards, which do not need it, stay up.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { Component, type ReactNode } from 'react';

interface Props {
  children: ReactNode;
}

export class MapErrorBoundary extends Component<Props, { failed: boolean }> {
  override state = { failed: false };

  static getDerivedStateFromError(): { failed: boolean } {
    return { failed: true };
  }

  override render(): ReactNode {
    return this.state.failed ? (
      <p
        role="alert"
        className="absolute inset-x-3 top-3 rounded-xl border border-line bg-surface p-3 text-sm"
      >
        The map could not be drawn on this device. The list of passages still
        works.
      </p>
    ) : (
      this.props.children
    );
  }
}
