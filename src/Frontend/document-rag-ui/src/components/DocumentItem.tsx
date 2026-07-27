import { Trash2, RotateCw, Clock, Loader2, CheckCircle2, AlertCircle } from "lucide-react";
import { Button } from "@/components/ui/button";
import { Badge } from "@/components/ui/badge";
import { cn } from "@/lib/utils";
import type { DocumentDto } from "@/types";

interface DocumentItemProps {
  document: DocumentDto;
  index: number;
  onDelete: () => void;
  onRetry: () => void;
}

const STATUS_ICONS = {
  Pending: Clock,
  Processing: Loader2,
  Completed: CheckCircle2,
  Failed: AlertCircle,
} as const;

const STATUS_ICON_CLASSES = {
  Pending: "text-muted-foreground",
  Processing: "text-blue-500 animate-spin",
  Completed: "text-green-600",
  Failed: "text-destructive",
} as const;

export function DocumentItem({ document, index, onDelete, onRetry }: DocumentItemProps) {
  const StatusIcon = STATUS_ICONS[document.status];
  const isFailed = document.status === "Failed";

  return (
    <div className="group flex flex-col gap-1 rounded-md px-2 py-1.5 text-sm">
      <div className="flex items-center gap-1.5">
        <span className="w-5 shrink-0 text-right text-xs tabular-nums text-muted-foreground">{index}.</span>
        <StatusIcon className={cn("size-3.5 shrink-0", STATUS_ICON_CLASSES[document.status])} aria-label={document.status} />
        <div className="min-w-0 flex-1">
          <p className="truncate text-foreground" title={document.fileName}>
            {document.fileName}
          </p>
          {document.tags.length > 0 && (
            <div className="mt-1 flex flex-wrap gap-1">
              {document.tags.map((tag) => (
                <Badge key={tag} variant="outline" className="text-xs">
                  {tag}
                </Badge>
              ))}
            </div>
          )}
        </div>
        {isFailed && (
          <Button
            variant="ghost"
            size="icon-xs"
            className="opacity-0 group-hover:opacity-100"
            onClick={onRetry}
            aria-label="Retry processing"
          >
            <RotateCw />
          </Button>
        )}
        <Button
          variant="ghost"
          size="icon-xs"
          className="opacity-0 group-hover:opacity-100"
          onClick={onDelete}
          aria-label="Delete document"
        >
          <Trash2 />
        </Button>
      </div>
      {isFailed && document.error && (
        <p className="ml-6 truncate text-xs text-destructive" title={document.error}>
          {document.error}
        </p>
      )}
    </div>
  );
}
