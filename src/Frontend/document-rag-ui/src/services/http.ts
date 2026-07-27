const BASE = "/api";

export async function extractErrorMessage(res: Response): Promise<string> {
  const text = await res.text();
  if (!text) return res.statusText;
  try {
    const body = JSON.parse(text) as { error?: string };
    return typeof body.error === "string" ? body.error : text;
  } catch {
    return text;
  }
}

export async function http<T>(path: string, init?: RequestInit): Promise<T> {
  const res = await fetch(`${BASE}${path}`, init);
  if (!res.ok) throw new Error(await extractErrorMessage(res));
  return res.status === 204 ? (undefined as T) : res.json();
}

export const json = (body: unknown): RequestInit => ({
  headers: { "Content-Type": "application/json" },
  body: JSON.stringify(body),
});
