import type { ComponentProps, MouseEvent } from "react";
import { navigate } from "@/lib/router";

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
