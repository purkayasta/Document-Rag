import { useCallback } from "react";
import { useDropzone } from "react-dropzone";
import { Card } from "@/components/ui/card";
import { cn } from "@/lib/utils";

interface DocumentUploadProps {
  onUpload: (file: File) => void;
}

export function DocumentUpload({ onUpload }: DocumentUploadProps) {
  const onDrop = useCallback(
    (files: File[]) => files.forEach(onUpload),
    [onUpload],
  );

  const { getRootProps, getInputProps, isDragActive } = useDropzone({
    onDrop,
    accept: {
      "application/pdf": [".pdf"],
      "application/vnd.openxmlformats-officedocument.wordprocessingml.document": [".docx"],
      "text/plain": [".txt"],
      "text/markdown": [".md"],
    },
  });

  return (
    <Card
      {...getRootProps()}
      className={cn(
        "cursor-pointer items-center justify-center border-dashed p-3 text-center text-xs text-muted-foreground transition-colors hover:border-foreground/30",
        isDragActive && "border-primary bg-muted/50",
      )}
    >
      <input {...getInputProps()} />
      <p>Drop a file or click to upload</p>
      <p className="mt-0.5">PDF, DOCX, TXT, MD</p>
    </Card>
  );
}
