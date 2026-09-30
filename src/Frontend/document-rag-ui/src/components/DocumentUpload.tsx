import { useState, type ChangeEvent, type DragEvent } from "react";
import { Card } from "@/components/ui/card";
import { cn } from "@/lib/utils";

const acceptedExtensions = [".pdf", ".docx", ".txt", ".md"];

const isAcceptedFile = (file: File) => acceptedExtensions.some((extension) => file.name.toLowerCase().endsWith(extension));

interface DocumentUploadProps {
  onUpload: (file: File) => void;
}

export function DocumentUpload({ onUpload }: DocumentUploadProps) {
  const [isDragActive, setIsDragActive] = useState(false);

  function uploadAcceptedFiles(files: FileList | null) {
    [...(files ?? [])].filter(isAcceptedFile).forEach(onUpload);
  }

  function handleDragOver(event: DragEvent<HTMLDivElement>) {
    event.preventDefault();
    setIsDragActive(true);
  }

  function handleDragLeave(event: DragEvent<HTMLDivElement>) {
    // Moving over a child element also fires dragleave; only reset when the pointer leaves the card itself.
    if (!event.currentTarget.contains(event.relatedTarget as Node | null)) setIsDragActive(false);
  }

  function handleDrop(event: DragEvent<HTMLDivElement>) {
    event.preventDefault();
    setIsDragActive(false);
    uploadAcceptedFiles(event.dataTransfer.files);
  }

  function handleFileSelected(event: ChangeEvent<HTMLInputElement>) {
    uploadAcceptedFiles(event.target.files);
    event.target.value = ""; // allow re-selecting the same file
  }

  return (
    <Card
      onDragOver={handleDragOver}
      onDragLeave={handleDragLeave}
      onDrop={handleDrop}
      className={cn(
        "border-dashed p-0 text-center text-xs text-muted-foreground transition-colors hover:border-foreground/30 has-focus-visible:ring-2 has-focus-visible:ring-ring",
        isDragActive && "border-primary bg-muted/50",
      )}
    >
      <label className="cursor-pointer p-3">
        <input type="file" multiple accept={acceptedExtensions.join(",")} className="sr-only" onChange={handleFileSelected} />
        <p>Drop a file or click to upload</p>
        <p className="mt-0.5">PDF, DOCX, TXT, MD</p>
      </label>
    </Card>
  );
}
