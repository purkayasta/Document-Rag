import { useSyncExternalStore, type ComponentProps, type MouseEvent } from "react";

function subscribeToHistory(onChange: () => void) {
  addEventListener("popstate", onChange);
  return () => removeEventListener("popstate", onChange);
}

/** Current URL pathname; re-renders on back/forward and on navigate(). */
export function usePathname() {
  return useSyncExternalStore(subscribeToHistory, () => location.pathname);
}

export function navigate(path: string) {
  if (path === location.pathname) return;
  history.pushState(null, "", path);
  dispatchEvent(new PopStateEvent("popstate"));
}

/** An <a> that navigates client-side; modified clicks (new tab, etc.) fall through to the browser. */
export function Link({ to, onClick, ...props }: ComponentProps<"a"> & { to: string }) {
  function handleClick(event: MouseEvent<HTMLAnchorElement>) {
    onClick?.(event);
    if (event.defaultPrevented || event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
    event.preventDefault();
    navigate(to);
  }

  return <a {...props} href={to} onClick={handleClick} />;
}
