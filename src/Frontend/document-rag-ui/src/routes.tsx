import { createBrowserRouter } from "react-router";
import { RootLayout } from "@/layouts/RootLayout";

// Pages load on first visit so each route ships in its own chunk.
export const router = createBrowserRouter([
  {
    path: "/",
    element: <RootLayout />,
    children: [
      { index: true, lazy: async () => ({ Component: (await import("@/pages/ChatPage")).ChatPage }) },
      { path: "chat/:sessionId", lazy: async () => ({ Component: (await import("@/pages/ChatPage")).ChatPage }) },
      { path: "documents", lazy: async () => ({ Component: (await import("@/pages/DocumentsPage")).DocumentsPage }) },
      { path: "logs", lazy: async () => ({ Component: (await import("@/pages/LogsPage")).LogsPage }) },
      { path: "health", lazy: async () => ({ Component: (await import("@/pages/HealthPage")).HealthPage }) },
    ],
  },
]);
