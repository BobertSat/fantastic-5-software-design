// Thin fetch wrapper for the EuroGlobe API. Errors come back as RFC 7807 problem details with a `code`
// (e.g. INVALID_CREDENTIALS, TWO_FACTOR_REQUIRED), which the screens use to decide what to show.

export class ApiError extends Error {
  constructor(
    readonly status: number,
    readonly code: string | undefined,
    message: string,
    /** Per-field messages of a 400 VALIDATION_FAILED, keyed like "email" or "local.personalCode". */
    readonly fields: Record<string, string[]> = {},
  ) {
    super(message);
    this.name = 'ApiError';
  }
}

interface ProblemDetails {
  title?: string;
  detail?: string;
  code?: string;
  errors?: Record<string, string[]>;
}

type TokenSource = () => string | null;
type UnauthorizedHandler = () => void;

let getToken: TokenSource = () => null;
let onUnauthorized: UnauthorizedHandler = () => {};

/** Wired up once by the AuthProvider, so every request carries the login token. */
export function configureClient(tokenSource: TokenSource, unauthorized: UnauthorizedHandler): void {
  getToken = tokenSource;
  onUnauthorized = unauthorized;
}

/** A FormData body (file upload) is sent as multipart/form-data; anything else as JSON. */
export async function apiRequest<T>(method: string, path: string, body?: unknown): Promise<T> {
  const headers: Record<string, string> = { Accept: 'application/json' };
  const token = getToken();
  if (token) {
    headers.Authorization = `Bearer ${token}`;
  }
  const form = body instanceof FormData;
  // For FormData the browser sets the multipart Content-Type itself, with the boundary.
  if (body !== undefined && !form) {
    headers['Content-Type'] = 'application/json';
  }

  const response = await fetch(path, {
    method,
    headers,
    body: body === undefined ? undefined : form ? body : JSON.stringify(body),
  });

  if (!response.ok) {
    const problem = await readProblem(response);
    // An expired or invalid token while signed in: drop it, so the app goes back to the login screen.
    if (response.status === 401 && token) {
      onUnauthorized();
    }
    throw new ApiError(response.status, problem.code, describe(problem, response.status), problem.errors ?? {});
  }

  if (response.status === 204) {
    return undefined as T;
  }
  return (await response.json()) as T;
}

/** A file from the API (e.g. a CSV statement): the content and the name the API gave it. */
export async function apiDownload(path: string, fallbackName: string): Promise<{ blob: Blob; fileName: string }> {
  const headers: Record<string, string> = {};
  const token = getToken();
  if (token) {
    headers.Authorization = `Bearer ${token}`;
  }

  const response = await fetch(path, { method: 'GET', headers });
  if (!response.ok) {
    const problem = await readProblem(response);
    if (response.status === 401 && token) {
      onUnauthorized();
    }
    throw new ApiError(response.status, problem.code, describe(problem, response.status), problem.errors ?? {});
  }

  const name = /filename="?([^";]+)"?/.exec(response.headers.get('Content-Disposition') ?? '')?.[1];
  return { blob: await response.blob(), fileName: name ?? fallbackName };
}

async function readProblem(response: Response): Promise<ProblemDetails> {
  try {
    const problem = (await response.json()) as ProblemDetails;
    return problem.errors ? { ...problem, errors: fieldErrors(problem.errors) } : problem;
  } catch {
    return {};
  }
}

/**
 * When the body can't be read as JSON (e.g. a number field sent as null), ASP.NET names the field "$.downPayment",
 * adds "request: The request field is required." and explains in .NET terms. Use the forms' names and plain words.
 */
export function fieldErrors(errors: Record<string, string[]>): Record<string, string[]> {
  const result: Record<string, string[]> = {};
  for (const [key, messages] of Object.entries(errors)) {
    const field = key.startsWith('$.') ? key.slice(2) : key;
    if (field === '$' || (field === 'request' && Object.keys(errors).length > 1)) {
      continue;
    }
    result[field] = messages.map((m) => (/could not be converted/i.test(m) ? 'Enter a valid value.' : m));
  }
  return Object.keys(result).length > 0 ? result : errors;
}

function describe(problem: ProblemDetails, status: number): string {
  if (problem.errors) {
    const first = Object.values(problem.errors).flat()[0];
    if (first) {
      return first;
    }
  }
  return problem.detail ?? problem.title ?? `Request failed (${status}).`;
}

/** What to show for a failed call: the API's message, or that the API can't be reached. */
export function errorMessage(error: unknown): string {
  return error instanceof ApiError ? error.message : 'Cannot reach the server. Is the API running?';
}
