import { createBrowserRouter } from "react-router";
import { RootLayout } from "@/layouts/RootLayout";
import { ChatPage } from "@/pages/ChatPage";
import { LogsPage } from "@/pages/LogsPage";
import { HealthPage } from "@/pages/HealthPage";
import { DocumentsPage } from "@/pages/DocumentsPage";

export const router = createBrowserRouter([
  {
    path: "/",
    element: <RootLayout />,
    children: [
      { index: true, element: <ChatPage /> },
      { path: "chat/:sessionId", element: <ChatPage /> },
      { path: "documents", element: <DocumentsPage /> },
      { path: "logs", element: <LogsPage /> },
      { path: "health", element: <HealthPage /> },
    ],
  },
]);
