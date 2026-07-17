import { Trash2 } from "lucide-react";
import { Button } from "@/components/ui/button";
import { Badge } from "@/components/ui/badge";
import type { DocumentDto } from "@/types";

interface DocumentItemProps {
  document: DocumentDto;
  index: number;
  onDelete: () => void;
}

export function DocumentItem({ document, index, onDelete }: DocumentItemProps) {
  return (
    <div className="group flex items-center gap-1.5 rounded-md px-2 py-1.5 text-sm">
      <span className="w-5 shrink-0 text-right text-xs tabular-nums text-muted-foreground">{index}.</span>
      <div className="min-w-0 flex-1">
        <p className="truncate text-foreground">{document.fileName}</p>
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
      <Button
        variant="ghost"
        size="icon-xs"
        className="opacity-0 group-hover:opacity-100"
        onClick={onDelete}
      >
        <Trash2 />
      </Button>
    </div>
  );
}
