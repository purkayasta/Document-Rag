/** Matches a pathname against a pattern like `/chat/:sessionId`; returns the params, or null when it doesn't match. */
export function matchPath(pattern: string, pathname: string): Record<string, string> | null {
  const patternSegments = pattern.split("/").filter(Boolean);
  const pathSegments = pathname.split("/").filter(Boolean);
  if (patternSegments.length !== pathSegments.length) return null;

  const params: Record<string, string> = {};
  for (const [index, segment] of patternSegments.entries()) {
    const pathSegment = pathSegments[index];
    if (segment.startsWith(":")) params[segment.slice(1)] = decodeURIComponent(pathSegment);
    else if (segment !== pathSegment) return null;
  }
  return params;
}
