// The page's light and dark choice: System (the device's setting, the default),
// Light or Dark, kept in localStorage. The choice is a class on <html> (dark or
// light, none for System), which is what the site's useTheme reads, so the map
// flips with the page.
import { useState } from 'react';

export type ThemeChoice = 'system' | 'light' | 'dark';

const KEY = 'splitter-analyzer-theme';
const CHOICES: ThemeChoice[] = ['system', 'light', 'dark'];

export function readChoice(): ThemeChoice {
  const stored = window.localStorage.getItem(KEY);
  return CHOICES.find((choice) => choice === stored) ?? 'system';
}

export function applyTheme(choice: ThemeChoice): void {
  const root = document.documentElement;
  root.classList.remove('light', 'dark');
  if (choice !== 'system') {
    root.classList.add(choice);
  }
}

export function useThemeChoice(): [ThemeChoice, (choice: ThemeChoice) => void] {
  const [choice, setChoice] = useState<ThemeChoice>(readChoice);
  return [
    choice,
    (next) => {
      window.localStorage.setItem(KEY, next);
      applyTheme(next);
      setChoice(next);
    },
  ];
}

const LABELS: Record<ThemeChoice, string> = { system: 'System', light: 'Light', dark: 'Dark' };

export function ThemeToggle({
  choice,
  onChoice,
}: {
  choice: ThemeChoice;
  onChoice: (choice: ThemeChoice) => void;
}) {
  return (
    <span role="group" aria-label="Colour theme">
      Theme:{' '}
      {CHOICES.map((option) => (
        <button
          key={option}
          type="button"
          aria-pressed={choice === option}
          onClick={() => {
            onChoice(option);
          }}
          style={{ fontWeight: choice === option ? 'bold' : 'normal', marginLeft: 4 }}
        >
          {LABELS[option]}
        </button>
      ))}
    </span>
  );
}
