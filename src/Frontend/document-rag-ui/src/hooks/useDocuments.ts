import { useEffect, useState } from "react";
import { toast } from "sonner";
import { documentService } from "@/services/documentService";
import type { DocumentDto } from "@/types";

export interface UploadingFile {
  id: string;
  name: string;
  progress: number;
}

const IN_FLIGHT_STATUSES = new Set(["Pending", "Processing"]);
const POLL_INTERVAL_MS = 2000;

interface DocumentPages {
  items: DocumentDto[];
  page: number;
  totalPages: number;
}

/** Fetches pages 1..upToPage and concatenates them, so a refresh keeps everything already loaded. */
async function fetchDocumentsThroughPage(upToPage: number): Promise<DocumentPages> {
  let items: DocumentDto[] = [];
  let page = 1;
  let totalPages = 1;
  for (let p = 1; p <= upToPage; p++) {
    const result = await documentService.list(p);
    items = items.concat(result.items);
    page = result.page;
    totalPages = result.totalPages;
  }
  return { items, page, totalPages };
}

export function useDocuments() {
  const [documents, setDocuments] = useState<DocumentDto[]>([]);
  const [page, setPage] = useState(1);
  const [totalPages, setTotalPages] = useState(1);
  const [loading, setLoading] = useState(true);
  const [uploading, setUploading] = useState<UploadingFile[]>([]);

  const hasInFlightDocument = documents.some((d) => IN_FLIGHT_STATUSES.has(d.status));

  function showDocuments(result: DocumentPages) {
    setDocuments(result.items);
    setPage(result.page);
    setTotalPages(result.totalPages);
  }

  useEffect(() => {
    let cancelled = false;
    fetchDocumentsThroughPage(1)
      .then((result) => {
        if (!cancelled) showDocuments(result);
      })
      .catch((err) => {
        if (!cancelled) toast.error(err instanceof Error ? err.message : "Failed to load documents");
      })
      .finally(() => {
        if (!cancelled) setLoading(false);
      });
    return () => {
      cancelled = true;
    };
  }, []);

  // Poll while any document is still being ingested, so status flips show up without a manual refresh.
  useEffect(() => {
    if (!hasInFlightDocument) return;

    let cancelled = false;
    const interval = setInterval(() => {
      fetchDocumentsThroughPage(page)
        .then((result) => {
          if (!cancelled) showDocuments(result);
        })
        .catch(() => {}); // transient poll failure — the next tick retries
    }, POLL_INTERVAL_MS);

    return () => {
      cancelled = true;
      clearInterval(interval);
    };
  }, [hasInFlightDocument, page]);

  /** Reloads every page loaded so far after a mutation, keeping the user's scroll depth. */
  async function refresh() {
    try {
      showDocuments(await fetchDocumentsThroughPage(page));
    } catch (err) {
      toast.error(err instanceof Error ? err.message : "Failed to load documents");
    }
  }

  async function loadMore() {
    if (page >= totalPages) return;
    try {
      const result = await documentService.list(page + 1);
      setDocuments((prev) => [...prev, ...result.items]);
      setPage(result.page);
      setTotalPages(result.totalPages);
    } catch (err) {
      toast.error(err instanceof Error ? err.message : "Failed to load more documents");
    }
  }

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

  async function retryDocument(id: number) {
    try {
      await documentService.retry(id);
      await refresh();
    } catch (err) {
      toast.error(err instanceof Error ? err.message : "Failed to retry document");
    }
  }

  return {
    documents,
    loading,
    uploading,
    hasMore: page < totalPages,
    loadMore,
    uploadDocument,
    deleteDocument,
    retryDocument,
  };
}
