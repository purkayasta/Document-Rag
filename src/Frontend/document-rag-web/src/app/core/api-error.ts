import { HttpErrorResponse } from '@angular/common/http';

/** Base path of the API; the dev server proxies it to the backend and strips the prefix. */
export const API_BASE = '/api';

/** Turns any thrown value into a message a person can act on (the API sends `{ error }` or plain text). */
export function getErrorMessage(error: unknown, fallback: string): string {
  if (error instanceof HttpErrorResponse) {
    if (error.status === 0) return 'The server is unreachable. Check that the API is running.';
    const body: unknown = error.error;
    if (typeof body === 'string' && body.trim() !== '') return readErrorText(body);
    if (
      body !== null &&
      typeof body === 'object' &&
      'error' in body &&
      typeof body.error === 'string'
    )
      return body.error;
    return error.statusText || fallback;
  }
  if (error instanceof Error && error.message !== '') return error.message;
  return fallback;
}

/** Reads an error response body that may be JSON `{ error }` or plain text. */
export function readErrorText(text: string): string {
  try {
    const parsed: unknown = JSON.parse(text);
    if (
      parsed !== null &&
      typeof parsed === 'object' &&
      'error' in parsed &&
      typeof parsed.error === 'string'
    )
      return parsed.error;
    return typeof parsed === 'string' ? parsed : text;
  } catch {
    return text;
  }
}
