import { http } from "@/services/http";
import type { DocumentDto, PagedResult } from "@/types";

export const documentService = {
  list: (page = 1, pageSize = 20): Promise<PagedResult<DocumentDto>> =>
    http(`/documents?page=${page}&pageSize=${pageSize}`),
  remove: (id: number): Promise<void> => http(`/documents/${id}`, { method: "DELETE" }),
  retry: (id: number): Promise<void> => http(`/documents/${id}/retry`, { method: "POST" }),

  upload: (file: File, onProgress?: (pct: number) => void): Promise<DocumentDto> =>
    new Promise((resolve, reject) => {
      const form = new FormData();
      form.append("file", file);
      const xhr = new XMLHttpRequest();
      xhr.open("POST", "/api/documents");
      xhr.upload.onprogress = (e) =>
        e.lengthComputable && onProgress?.(Math.round((e.loaded / e.total) * 100));
      xhr.onload = () =>
        xhr.status >= 200 && xhr.status < 300
          ? resolve(JSON.parse(xhr.responseText))
          : reject(new Error(xhr.responseText || xhr.statusText));
      xhr.onerror = () => reject(new Error("Upload failed"));
      xhr.send(form);
    }),
};
