import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import { ThemeProvider } from "@/components/theme-provider";
import { Toaster } from "@/components/ui/sonner";
import { RootLayout } from "@/layouts/RootLayout";
import "./index.css";

createRoot(document.getElementById("root")!).render(
  <StrictMode>
    <ThemeProvider defaultTheme="system" storageKey="document-rag-theme">
      <RootLayout />
      <Toaster position="top-right" />
    </ThemeProvider>
  </StrictMode>,
);
