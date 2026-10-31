import { isApiError } from "../api/errors";

/** The retryable-error state (R18): what failed, the request ID to quote, and a retry. */
export function RetryableError({ error, onRetry, what }: { error: unknown; onRetry: () => void; what: string }) {
  const requestId = isApiError(error) ? error.requestId : undefined;
  return (
    <div role="alert" className="error">
      <p>
        Couldn't load {what}.{requestId && ` (request ${requestId})`}
      </p>
      <button type="button" onClick={onRetry}>
        Try again
      </button>
    </div>
  );
}
