import { useCallback, useEffect, useState } from "react";
import { toast } from "sonner";
import { documentService } from "@/services/documentService";
import type { DocumentDto } from "@/types";

export interface UploadingFile {
  id: string;
  name: string;
  progress: number;
}

export function useDocuments() {
  const [documents, setDocuments] = useState<DocumentDto[]>([]);
  const [loading, setLoading] = useState(true);
  const [uploading, setUploading] = useState<UploadingFile[]>([]);

  const refresh = useCallback(async () => {
    try {
      setDocuments(await documentService.list());
    } catch (err) {
      toast.error(err instanceof Error ? err.message : "Failed to load documents");
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    refresh();
  }, [refresh]);

  async function uploadDocument(file: File) {
    const id = crypto.randomUUID();
    setUploading((prev) => [...prev, { id, name: file.name, progress: 0 }]);
    try {
      await documentService.upload(file, (pct) =>
        setUploading((prev) => prev.map((u) => (u.id === id ? { ...u, progress: pct } : u))),
      );
      await refresh();
    } catch (err) {
      toast.error(err instanceof Error ? err.message : `Failed to upload ${file.name}`);
    } finally {
      setUploading((prev) => prev.filter((u) => u.id !== id));
    }
  }

  async function deleteDocument(id: number) {
    try {
      await documentService.remove(id);
      await refresh();
    } catch (err) {
      toast.error(err instanceof Error ? err.message : "Failed to delete document");
    }
  }

  return { documents, loading, uploading, uploadDocument, deleteDocument };
}
