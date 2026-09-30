import { useState } from "react";
import { Menu } from "lucide-react";
import { NavLink, Outlet, useNavigate, useParams } from "react-router";
import { Button } from "@/components/ui/button";
import { Sheet, SheetContent, SheetTitle } from "@/components/ui/sheet";
import { ModeToggle } from "@/components/mode-toggle";
import { Sidebar } from "@/components/Sidebar";
import { useSessions } from "@/hooks/useSessions";

export type RootOutletContext = { onReplyCompleted: (sessionId: number) => void };

const linkClass = ({ isActive }: { isActive: boolean }) =>
  isActive ? "text-foreground" : "text-muted-foreground";

export function RootLayout() {
  const navigate = useNavigate();
  const { sessionId } = useParams();
  const [mobileOpen, setMobileOpen] = useState(false);

  const {
    sessions,
    loading: sessionsLoading,
    hasMore: sessionsHasMore,
    loadMore: loadMoreSessions,
    createSession,
    renameSession,
    generateTitle,
    deleteSession,
  } = useSessions();

  async function handleNewChat() {
    const id = await createSession();
    if (id !== null) navigate(`/chat/${id}`);
    setMobileOpen(false);
  }

  function handleSelectSession(id: number) {
    navigate(`/chat/${id}`);
    setMobileOpen(false);
  }

  async function handleDeleteSession(id: number) {
    await deleteSession(id);
    if (sessionId && Number(sessionId) === id) navigate("/");
  }

  const sidebar = (
    <Sidebar
      sessions={sessions}
      sessionsLoading={sessionsLoading}
      sessionsHasMore={sessionsHasMore}
      onLoadMoreSessions={loadMoreSessions}
      activeSessionId={sessionId ? Number(sessionId) : undefined}
      onSelectSession={handleSelectSession}
      onNewChat={handleNewChat}
      onRenameSession={renameSession}
      onDeleteSession={handleDeleteSession}
    />
  );

  return (
    <div className="flex h-svh flex-col">
      <header className="flex items-center gap-2 border-b px-3 py-2">
        <Button
          variant="ghost"
          size="icon"
          className="md:hidden"
          onClick={() => setMobileOpen(true)}
        >
          <Menu />
        </Button>
        <NavLink to="/" className="font-medium text-foreground">
          Document Rag
        </NavLink>
        <nav className="flex items-center gap-1">
          <Button variant="ghost" size="sm" nativeButton={false} render={<NavLink to="/" className={linkClass} />}>
            Chat
          </Button>
          <Button variant="ghost" size="sm" nativeButton={false} render={<NavLink to="/documents" className={linkClass} />}>
            Documents
          </Button>
          <Button variant="ghost" size="sm" nativeButton={false} render={<NavLink to="/logs" className={linkClass} />}>
            Logs
          </Button>
          <Button variant="ghost" size="sm" nativeButton={false} render={<NavLink to="/health" className={linkClass} />}>
            Health
          </Button>
        </nav>
        <div className="ml-auto">
          <ModeToggle />
        </div>
      </header>

      <div className="flex min-h-0 flex-1">
        <aside className="hidden w-64 shrink-0 border-r md:block">{sidebar}</aside>

        <Sheet open={mobileOpen} onOpenChange={setMobileOpen}>
          <SheetContent side="left" className="p-0">
            <SheetTitle className="sr-only">Navigation</SheetTitle>
            {sidebar}
          </SheetContent>
        </Sheet>

        <main className="min-w-0 flex-1">
          <Outlet context={{ onReplyCompleted: generateTitle } satisfies RootOutletContext} />
        </main>
      </div>
    </div>
  );
}
