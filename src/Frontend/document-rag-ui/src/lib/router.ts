import { useSyncExternalStore } from "react";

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
