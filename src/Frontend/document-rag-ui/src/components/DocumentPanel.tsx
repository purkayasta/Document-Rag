import { Separator } from "@/components/ui/separator";
import { DocumentList } from "@/components/DocumentList";
import { DocumentUpload } from "@/components/DocumentUpload";
import type { UploadingFile } from "@/hooks/useDocuments";
import type { DocumentDto } from "@/types";

interface DocumentPanelProps {
  documents: DocumentDto[];
  uploading: UploadingFile[];
  loading: boolean;
  onUpload: (file: File) => void;
  onDelete: (id: number) => void;
}

export function DocumentPanel({ documents, uploading, loading, onUpload, onDelete }: DocumentPanelProps) {
  return (
    <div className="flex flex-col gap-2">
      <Separator />
      <p className="px-2 text-xs font-medium text-muted-foreground">Documents</p>
      <DocumentList documents={documents} uploading={uploading} loading={loading} onDelete={onDelete} />
      <div className="px-1">
        <DocumentUpload onUpload={onUpload} />
      </div>
    </div>
  );
}
