/*
 * Module Name
 *
 *      theme.ts
 *
 * Reference
 *
 *      docs/architecture/site/site-design.md section 4
 *
 * Abstract
 *
 *      Follow the device's light/dark setting unless the visitor picks one.
 *
 * Author
 *
 *      Navin Pai
 *
 */
export const THEME_STORAGE_KEY = 'nasha-theme';

export type ThemePreference = 'system' | 'light' | 'dark';
export type Theme = 'light' | 'dark';

export function parseThemePreference(
  stored: string | null | undefined,
): ThemePreference {
  return stored === 'light' || stored === 'dark' ? stored : 'system';
}

export function resolveTheme(
  preference: ThemePreference,
  systemPrefersDark: boolean,
): Theme {
  if (preference === 'system') {
    return systemPrefersDark ? 'dark' : 'light';
  }
  return preference;
}

export function applyTheme(
  root: HTMLElement,
  preference: ThemePreference,
  theme: Theme,
): void {
  root.classList.toggle('dark', theme === 'dark');
  root.classList.toggle('light', theme === 'light');
  root.setAttribute('data-theme-preference', preference);
}

// Inlined in <head> so the right theme is set before first paint. Mirrors the
// functions above.
export const themeBootScript = `(function(){var p=null;try{p=localStorage.getItem(${JSON.stringify(
  THEME_STORAGE_KEY,
)})}catch(e){}if(p!=='light'&&p!=='dark')p='system';var d=p==='dark'||(p==='system'&&matchMedia('(prefers-color-scheme: dark)').matches);var r=document.documentElement;r.classList.toggle('dark',d);r.classList.toggle('light',!d);r.dataset.themePreference=p;})();`;
