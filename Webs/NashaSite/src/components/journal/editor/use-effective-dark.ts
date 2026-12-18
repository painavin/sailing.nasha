/*
 * Module Name
 *
 *      use-effective-dark.ts
 *
 * Reference
 *
 *      docs/architecture/site/post-editor.md section 5.3
 *
 * Abstract
 *
 *      Puts the class "dark" on the page body while the site is dark by the
 *      visitor's choice or by the device, so the copied template's dark styles
 *      (written for a ".dark" ancestor, also for its menus drawn outside the
 *      editor) apply.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { useEffect } from 'react';

function effectiveDark(): boolean {
  const root = document.documentElement;
  if (root.classList.contains('dark')) {
    return true;
  }
  if (root.classList.contains('light')) {
    return false;
  }
  return window.matchMedia('(prefers-color-scheme: dark)').matches;
}

export function useEffectiveDark(): void {
  useEffect(() => {
    const media = window.matchMedia('(prefers-color-scheme: dark)');
    const apply = () => {
      document.body.classList.toggle('dark', effectiveDark());
    };
    apply();
    media.addEventListener('change', apply);
    const observer = new MutationObserver(apply);
    observer.observe(document.documentElement, {
      attributes: true,
      attributeFilter: ['class'],
    });
    return () => {
      media.removeEventListener('change', apply);
      observer.disconnect();
      document.body.classList.remove('dark');
    };
  }, []);
}
