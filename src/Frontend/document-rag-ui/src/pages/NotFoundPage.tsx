import { FileQuestion } from "lucide-react";
import { Button } from "@/components/ui/button";
import { Link } from "@/components/Link";
import { usePathname } from "@/lib/router";

export function NotFoundPage() {
  const pathname = usePathname();

  return (
    <div className="flex h-full flex-col items-center justify-center gap-3 p-6 text-center">
      <FileQuestion className="size-12 text-muted-foreground" aria-hidden />
      <h1 className="text-lg font-medium">Page not found</h1>
      <p className="text-sm text-muted-foreground">
        Nothing lives at <code className="rounded bg-muted px-1">{pathname}</code>.
      </p>
      <Button size="sm" nativeButton={false} render={<Link to="/" />}>
        Back to chat
      </Button>
    </div>
  );
}
