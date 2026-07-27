import { useDocuments } from "@/hooks/useDocuments";
import { DocumentUpload } from "@/components/DocumentUpload";
import { DocumentList } from "@/components/DocumentList";

export function DocumentsPage() {
  const { documents, loading, uploading, hasMore, loadMore, uploadDocument, deleteDocument, retryDocument } =
    useDocuments();

  return (
    <div className="mx-auto flex h-full max-w-2xl flex-col gap-4 p-4">
      <div>
        <h1 className="text-lg font-medium">Documents</h1>
        <p className="text-sm text-muted-foreground">
          Upload files to index them for retrieval. PDF, DOCX, TXT, MD.
        </p>
      </div>

      <DocumentUpload onUpload={uploadDocument} />

      <div className="min-h-0 flex-1">
        <DocumentList
          documents={documents}
          uploading={uploading}
          loading={loading}
          hasMore={hasMore}
          onLoadMore={loadMore}
          onDelete={deleteDocument}
          onRetry={retryDocument}
        />
      </div>
    </div>
  );
}
