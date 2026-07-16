import { Plus } from "lucide-react";
import { Button } from "@/components/ui/button";
import { SessionList } from "@/components/SessionList";
import { DocumentPanel } from "@/components/DocumentPanel";
import type { UploadingFile } from "@/hooks/useDocuments";
import type { DocumentDto, SessionListItemDto } from "@/types";

interface SidebarProps {
  sessions: SessionListItemDto[];
  sessionsLoading: boolean;
  activeSessionId?: number;
  onSelectSession: (id: number) => void;
  onNewChat: () => void;
  onRenameSession: (id: number, title: string) => void;
  onDeleteSession: (id: number) => void;
  documents: DocumentDto[];
  documentsLoading: boolean;
  uploading: UploadingFile[];
  onUploadDocument: (file: File) => void;
  onDeleteDocument: (id: number) => void;
}

export function Sidebar({
  sessions,
  sessionsLoading,
  activeSessionId,
  onSelectSession,
  onNewChat,
  onRenameSession,
  onDeleteSession,
  documents,
  documentsLoading,
  uploading,
  onUploadDocument,
  onDeleteDocument,
}: SidebarProps) {
  return (
    <div className="flex h-full flex-col gap-2 p-2">
      <Button variant="outline" className="justify-start gap-1.5" onClick={onNewChat}>
        <Plus /> New Chat
      </Button>

      <div className="min-h-0 flex-1">
        <SessionList
          sessions={sessions}
          loading={sessionsLoading}
          activeSessionId={activeSessionId}
          onSelect={onSelectSession}
          onRename={onRenameSession}
          onDelete={onDeleteSession}
        />
      </div>

      <DocumentPanel
        documents={documents}
        uploading={uploading}
        loading={documentsLoading}
        onUpload={onUploadDocument}
        onDelete={onDeleteDocument}
      />
    </div>
  );
}
