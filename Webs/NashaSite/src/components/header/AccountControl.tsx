/*
 * Module Name
 *
 *      AccountControl.tsx
 *
 * Abstract
 *
 *      Exports AccountControl, AccountView.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { countedFetch } from '../../api/in-flight';
import {
  useEffect,
  useId,
  useReducer,
  useRef,
  useState,
  type FocusEvent,
} from 'react';
import {
  checkAccount,
  GUEST_MENU_NOTE,
  MENU_CLOSED,
  menuReducer,
  type AccountState,
  type SignedInAccount,
} from '../../lib/account-control';
import {
  cameFromSignInUrl,
  markSignIn,
  takeSignInMarker,
} from '../../lib/guest-landing';
import { isGuest } from '../../pages/account/_account';
import {
  browserStorage,
  clearRolesCache,
  PLACEHOLDER_ATTRIBUTE,
  ROLES_CHECKED_ATTRIBUTE,
} from '../../lib/roles-cache';
import {
  ACCOUNT_PATH,
  applyRoleVisibility,
  ROLE_GATED_SELECTOR,
  SIGN_OUT_PATH,
  signInHref,
  TABS_CHANGED_EVENT,
} from '../../lib/site-tabs';

interface Props {
  // The page's own path at build time; replaced by the real path and query once
  // the page runs.
  returnPath: string;
}

const iconProps = {
  viewBox: '0 0 24 24',
  fill: 'none',
  stroke: 'currentColor',
  strokeWidth: 2,
  strokeLinecap: 'round',
  strokeLinejoin: 'round',
  'aria-hidden': true,
  focusable: false,
} as const;

// Who is signed in comes from /.auth/me and /api/me after load, so the static
// page is the same for everyone.
export default function AccountControl({ returnPath }: Props) {
  const [view, setView] = useState<{ account: AccountState; path: string }>({
    account: { kind: 'checking' },
    path: returnPath,
  });

  useEffect(() => {
    const unmounted = new AbortController();
    const storage = browserStorage();
    // Taken here, before any await, so it is one-shot per page load whatever
    // the checks do.
    const fromSignIn =
      takeSignInMarker(storage, Date.now()) ||
      cameFromSignInUrl(window.location.search);
    void checkAccount({
      // Counted so the footer's health check waits for it; /.auth/me is SWA's,
      // but counting it is harmless.
      fetchFn: countedFetch((input, init) => fetch(input, init)),
      storage,
      now: () => Date.now(),
      arrival: {
        fromSignIn,
        pathname: window.location.pathname,
        // replace, not assign: Back must not return to the page that sent the
        // Guest away.
        redirect: (path) => {
          window.location.replace(path);
        },
      },
      showTabs: (roles) => {
        applyRoleVisibility(
          document.querySelectorAll<HTMLElement>(ROLE_GATED_SELECTOR),
          roles,
        );
        // Tells the inline first-paint script (roles-cache.ts) that a real
        // check has drawn the tabs.
        document.documentElement.setAttribute(ROLES_CHECKED_ATTRIBUTE, '');
        document.dispatchEvent(new Event(TABS_CHANGED_EVENT));
      },
      showAccount: (account) => {
        setView({
          account,
          path: `${window.location.pathname}${window.location.search}`,
        });
      },
      cancelled: () => unmounted.signal.aborted,
    });
    return () => {
      unmounted.abort();
    };
  }, []);

  return (
    <AccountView account={view.account} signInHref={signInHref(view.path)} />
  );
}

interface ViewProps {
  account: AccountState;
  signInHref: string;
}

export function AccountView({ account, signInHref: href }: ViewProps) {
  if (account.kind !== 'signedIn') {
    // While checking too: it works without JavaScript, and most visitors are
    // signed out.
    return (
      <>
        <a
          href={href}
          // global.css hides this one, same size, while the roles cache says
          // someone is signed in.
          {...(account.kind === 'checking'
            ? { 'data-account-checking': '' }
            : {})}
          onClick={() => {
            markSignIn(browserStorage(), Date.now());
          }}
          className="inline-flex min-h-10 items-center rounded-full border-2 border-ink bg-ink px-4 font-semibold whitespace-nowrap text-page transition-colors hover:border-nasha-ocean hover:bg-nasha-ocean hover:text-nasha-sailcloth max-[479px]:px-3.5"
        >
          Sign in
        </a>
        {account.kind === 'checking' ? <PlaceholderChip /> : null}
      </>
    );
  }
  return <AccountMenu account={account} />;
}

// The empty innerHTML makes React leave the script-filled text alone; with
// plain empty spans, hydration wipes it.
function PlaceholderChip() {
  return (
    <div
      {...{ [PLACEHOLDER_ATTRIBUTE]: '' }}
      aria-hidden="true"
      className="hidden min-h-10 items-center gap-2 rounded-full border border-line bg-surface py-0 pr-2.5 pl-1 font-semibold max-[479px]:gap-1 max-[479px]:pr-2"
    >
      <span
        data-who-initial=""
        suppressHydrationWarning
        dangerouslySetInnerHTML={{ __html: '' }}
        className="grid size-8 place-items-center rounded-full bg-ink font-display text-base font-bold text-page"
      />
      <span
        data-who-name=""
        suppressHydrationWarning
        dangerouslySetInnerHTML={{ __html: '' }}
        className="max-[479px]:sr-only"
      />
      <svg {...iconProps} strokeWidth={2.4} className="size-3.5">
        <path d="M6 9l6 6 6-6" />
      </svg>
    </div>
  );
}

function AccountMenu({ account }: { account: SignedInAccount }) {
  const [menu, dispatch] = useReducer(menuReducer, MENU_CLOSED);
  const menuId = useId();
  const containerRef = useRef<HTMLDivElement>(null);
  const buttonRef = useRef<HTMLButtonElement>(null);
  const firstItemRef = useRef<HTMLAnchorElement>(null);

  useEffect(() => {
    if (menu.focus === 'first-item') {
      firstItemRef.current?.focus();
    } else if (menu.focus === 'button') {
      buttonRef.current?.focus();
    }
  }, [menu]);

  useEffect(() => {
    if (!menu.open) {
      return;
    }
    const onClick = (event: MouseEvent) => {
      if (
        !(event.target instanceof Node) ||
        !containerRef.current?.contains(event.target)
      ) {
        dispatch({ type: 'click-outside' });
      }
    };
    document.addEventListener('click', onClick);
    return () => {
      document.removeEventListener('click', onClick);
    };
  }, [menu.open]);

  const onBlur = (event: FocusEvent<HTMLDivElement>) => {
    const next = event.relatedTarget;
    if (next instanceof Node && !event.currentTarget.contains(next)) {
      dispatch({ type: 'focus-left' });
    }
  };

  return (
    <div
      ref={containerRef}
      className="relative"
      onBlur={onBlur}
      onKeyDown={(event) => {
        if (event.key === 'Escape' && menu.open) {
          event.preventDefault();
          dispatch({ type: 'escape' });
        }
      }}
    >
      <button
        ref={buttonRef}
        type="button"
        aria-expanded={menu.open}
        aria-controls={menuId}
        onClick={() => {
          dispatch({ type: 'toggle' });
        }}
        className="inline-flex min-h-10 cursor-pointer items-center gap-2 rounded-full border border-line bg-surface py-0 pr-2.5 pl-1 font-semibold max-[479px]:gap-1 max-[479px]:pr-2"
      >
        <span
          aria-hidden="true"
          className="grid size-8 place-items-center rounded-full bg-ink font-display text-base font-bold text-page"
        >
          {account.initial}
        </span>
        <span className="sr-only">Account menu, signed in as </span>
        <span className="max-[479px]:sr-only">{account.name}</span>
        <svg
          {...iconProps}
          strokeWidth={2.4}
          className={menu.open ? 'size-3.5 rotate-180' : 'size-3.5'}
        >
          <path d="M6 9l6 6 6-6" />
        </svg>
      </button>
      <div
        id={menuId}
        hidden={!menu.open}
        className="account-menu absolute top-[calc(100%+8px)] right-0 z-50 w-[min(18rem,calc(100vw-24px))] rounded-2xl border border-line bg-surface p-2 shadow-[0_10px_30px_rgb(21_48_102/0.14)] dark:shadow-[0_10px_30px_rgb(0_0_0/0.45)]"
      >
        <div className="mb-1.5 border-b border-line px-3 pt-2.5 pb-3">
          <p className="font-bold break-words">{account.name}</p>
          <p className="text-ink-muted">Signed in · {account.roleLabel}</p>
          {isGuest(account.roles) ? (
            <p className="mt-1 text-ink-muted">{GUEST_MENU_NOTE}</p>
          ) : null}
        </div>
        <ul>
          <li>
            <a ref={firstItemRef} href={ACCOUNT_PATH} className={menuLinkClass}>
              <svg {...iconProps} className={menuIconClass}>
                <circle cx="12" cy="8" r="4" />
                <path d="M4 21a8 8 0 0 1 16 0" />
              </svg>
              Account
            </a>
          </li>
          <li>
            <a
              href={SIGN_OUT_PATH}
              className={menuLinkClass}
              onClick={() => {
                // Before navigating, so the next page can't draw the last
                // person's tabs.
                clearRolesCache(browserStorage());
              }}
            >
              <svg {...iconProps} className={menuIconClass}>
                <path d="M15 4h4v16h-4M10 8l-4 4 4 4M6 12h10" />
              </svg>
              Sign out
            </a>
          </li>
        </ul>
      </div>
    </div>
  );
}

const menuLinkClass =
  'flex min-h-11 items-center gap-2.5 rounded-[10px] px-3 font-semibold no-underline hover:bg-nasha-pale-blue/40 dark:hover:bg-black/20';
const menuIconClass = 'size-[18px] text-ink-muted';
