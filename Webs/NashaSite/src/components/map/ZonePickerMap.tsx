/*
 * Module Name
 *
 *      ZonePickerMap.tsx
 *
 * Abstract
 *
 *      The island that lazy-loads the zone picker, so the map library reaches the settings page only when a zone
 *      dialog opens.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { lazy, Suspense } from 'react';
import type { ZonePickerProps } from './types';

const Picker = lazy(() => import('./MapLibreZonePicker'));

export default function ZonePickerMap(props: ZonePickerProps) {
  return (
    <Suspense fallback={<p role="status">Loading the map…</p>}>
      <Picker {...props} />
    </Suspense>
  );
}
