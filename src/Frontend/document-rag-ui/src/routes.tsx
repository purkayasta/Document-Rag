import { createBrowserRouter } from "react-router";
import { RootLayout } from "@/layouts/RootLayout";
import { ChatPage } from "@/pages/ChatPage";
import { LogsPage } from "@/pages/LogsPage";

export const router = createBrowserRouter([
  {
    path: "/",
    element: <RootLayout />,
    children: [
      { index: true, element: <ChatPage /> },
      { path: "chat/:sessionId", element: <ChatPage /> },
      { path: "logs", element: <LogsPage /> },
    ],
  },
]);
