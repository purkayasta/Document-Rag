import { lazy, type ComponentType } from "react";
import { matchPath } from "@/lib/matchPath";
import { usePathname } from "@/lib/router";

export interface PageProps {
  params: Record<string, string>;
  onReplyCompleted: (sessionId: number) => void;
}

// Pages load on first visit so each route ships in its own chunk.
const ChatPage = lazy(async () => ({ default: (await import("@/pages/ChatPage")).ChatPage }));
const DocumentsPage = lazy(async () => ({ default: (await import("@/pages/DocumentsPage")).DocumentsPage }));
const LogsPage = lazy(async () => ({ default: (await import("@/pages/LogsPage")).LogsPage }));
const HealthPage = lazy(async () => ({ default: (await import("@/pages/HealthPage")).HealthPage }));
const NotFoundPage = lazy(async () => ({ default: (await import("@/pages/NotFoundPage")).NotFoundPage }));

const noParams: Record<string, string> = {};

const routes: { path: string; Page: ComponentType<PageProps> }[] = [
  { path: "/", Page: ChatPage },
  { path: "/chat/:sessionId", Page: ChatPage },
  { path: "/documents", Page: DocumentsPage },
  { path: "/logs", Page: LogsPage },
  { path: "/health", Page: HealthPage },
];

/** The route matching the current URL, with its params; falls back to NotFoundPage. */
export function useCurrentRoute() {
  const pathname = usePathname();
  for (const { path, Page } of routes) {
    const params = matchPath(path, pathname);
    if (params) return { Page, params };
  }
  return { Page: NotFoundPage, params: noParams };
}
