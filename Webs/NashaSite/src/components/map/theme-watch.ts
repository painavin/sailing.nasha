/*
 * Module Name
 *
 *      theme-watch.ts
 *
 * Reference
 *
 *      docs/architecture/site/site-design.md section 4
 *
 * Abstract
 *
 *      Which theme is showing: the.dark /.light class the boot script and the
 *      theme toggle set on <html>, or the device setting when neither is there.
 *      Calls back on every change so the map can swap its style.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { MapTheme } from './types';

export function currentTheme(
  root: HTMLElement,
  systemPrefersDark: boolean,
): MapTheme {
  if (root.classList.contains('dark')) {
    return 'dark';
  }
  if (root.classList.contains('light')) {
    return 'light';
  }
  return systemPrefersDark ? 'dark' : 'light';
}

export function watchTheme(onChange: (theme: MapTheme) => void): () => void {
  const root = document.documentElement;
  const media = window.matchMedia('(prefers-color-scheme: dark)');
  const update = () => {
    onChange(currentTheme(root, media.matches));
  };
  const observer = new MutationObserver(update);
  observer.observe(root, { attributes: true, attributeFilter: ['class'] });
  media.addEventListener('change', update);
  return () => {
    observer.disconnect();
    media.removeEventListener('change', update);
  };
}
