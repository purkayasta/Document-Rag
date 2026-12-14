import { useEffect, useState } from "react";
import { CheckCircle2, XCircle, RefreshCw } from "lucide-react";
import { healthService, type HealthReport } from "@/services/healthService";
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Skeleton } from "@/components/ui/skeleton";

const labels: Record<keyof HealthReport, string> = {
  database: "Database",
  embeddingModel: "Embedding Model",
  chatModel: "Chat Model",
  enrichmentModel: "Enrichment Model",
};

interface HealthResult {
  report: HealthReport | null;
  error: string | null;
}

async function checkHealth(): Promise<HealthResult> {
  try {
    return { report: await healthService.check(), error: null };
  } catch (e) {
    return { report: null, error: e instanceof Error ? e.message : "Failed to reach the server" };
  }
}

export function HealthPage() {
  const [report, setReport] = useState<HealthReport | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  function showResult(result: HealthResult) {
    setReport(result.report);
    setError(result.error);
    setLoading(false);
  }

  useEffect(() => {
    let cancelled = false;
    checkHealth().then((result) => {
      if (!cancelled) showResult(result);
    });
    return () => {
      cancelled = true;
    };
  }, []);

  async function refresh() {
    setLoading(true);
    showResult(await checkHealth());
  }

  const checks = report
    ? (Object.keys(labels) as (keyof HealthReport)[]).map((key) => ({
        key,
        label: labels[key],
        name: report[key].name,
        ok: report[key].ok,
      }))
    : [];
  const allOk = checks.length > 0 && checks.every((c) => c.ok);

  return (
    <div className="mx-auto flex max-w-xl flex-col gap-4 p-4">
      <div className="flex items-center justify-between">
        <h1 className="text-lg font-medium">System Health</h1>
        <Button size="sm" variant="outline" onClick={refresh} disabled={loading} className="gap-1.5">
          <RefreshCw className={loading ? "animate-spin" : ""} /> Refresh
        </Button>
      </div>

      <Card>
        <CardHeader>
          <CardTitle className="flex items-center gap-2">
            {!loading && !error && (
              allOk ? (
                <CheckCircle2 className="text-green-500" />
              ) : (
                <XCircle className="text-red-500" />
              )
            )}
            {loading
              ? "Checking…"
              : error
                ? "Unreachable"
                : allOk
                  ? "All systems operational"
                  : "Degraded"}
          </CardTitle>
        </CardHeader>
        <CardContent className="flex flex-col gap-3">
          {error && <p className="text-sm text-red-500">{error}</p>}

          {loading &&
            [0, 1, 2, 3].map((i) => <Skeleton key={i} className="h-9 w-full" />)}

          {!loading &&
            !error &&
            checks.map((c) => (
              <div
                key={c.key}
                className="flex items-center justify-between rounded-md border px-3 py-2"
              >
                <div className="flex flex-col">
                  <span className="text-sm">{c.label}</span>
                  <span className="text-xs text-muted-foreground">{c.name}</span>
                </div>
                <Badge
                  variant="outline"
                  className={
                    c.ok
                      ? "border-green-500/40 text-green-500"
                      : "border-red-500/40 text-red-500"
                  }
                >
                  {c.ok ? "OK" : "Down"}
                </Badge>
              </div>
            ))}
        </CardContent>
      </Card>
    </div>
  );
}
