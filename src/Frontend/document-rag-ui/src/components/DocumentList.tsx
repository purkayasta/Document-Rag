import { ScrollArea } from "@/components/ui/scroll-area";
import { Skeleton } from "@/components/ui/skeleton";
import { Progress } from "@/components/ui/progress";
import { Button } from "@/components/ui/button";
import { DocumentItem } from "@/components/DocumentItem";
import type { UploadingFile } from "@/hooks/useDocuments";
import type { DocumentDto } from "@/types";

interface DocumentListProps {
  documents: DocumentDto[];
  uploading: UploadingFile[];
  loading: boolean;
  hasMore: boolean;
  onLoadMore: () => void;
  onDelete: (id: number) => void;
  onRetry: (id: number) => void;
}

export function DocumentList({
  documents,
  uploading,
  loading,
  hasMore,
  onLoadMore,
  onDelete,
  onRetry,
}: DocumentListProps) {
  if (loading) {
    return (
      <div className="flex flex-col gap-1.5 px-1">
        {Array.from({ length: 3 }).map((_, i) => (
          <Skeleton key={i} className="h-8 w-full" />
        ))}
      </div>
    );
  }

  return (
    <ScrollArea className="h-full">
      <div className="flex flex-col gap-0.5 px-1">
        {uploading.map((file) => (
          <div key={file.id} className="flex flex-col gap-1 px-2 py-1.5">
            <p className="truncate text-sm text-muted-foreground">{file.name}</p>
            <Progress value={file.progress} className="h-1.5" />
          </div>
        ))}
        {documents.map((document, index) => (
          <DocumentItem
            key={document.id}
            index={index + 1}
            document={document}
            onDelete={() => onDelete(document.id)}
            onRetry={() => onRetry(document.id)}
          />
        ))}
        {hasMore && (
          <Button variant="ghost" size="sm" className="mt-1" onClick={onLoadMore}>
            Load more
          </Button>
        )}
      </div>
    </ScrollArea>
  );
}
