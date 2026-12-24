# Errors and support

Decision: [ADR-0006](adr/0006-error-handling.md).

## Response format (RFC 9457 Problem Details)
`Content-Type: application/problem+json`
```json
{
  "type": "https://errors.platform.local/tenant/not-found",
  "title": "Tenant not found",
  "status": 404,
  "detail": "Tenant 'acme' does not exist.",
  "instance": "/api/tenants/acme",
  "code": "TENANT.NOT_FOUND",
  "traceId": "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01",
  "errors": { "name": ["VALIDATION.REQUIRED"] }
}
```
- `code`: stable identifier, contract with clients. The SPA uses it as translation key.
- `traceId`: W3C trace id, always present. Shown to the user as **support code**.
- `errors`: only for validation (field → list of codes).
- `detail` is for developers; never contains stack traces, SQL, or personal data.

## Error types → HTTP status
| `ErrorType` | Status |
|---|---|
| Validation | 400 |
| Unauthorized | 401 |
| Forbidden | 403 |
| NotFound | 404 |
| Conflict | 409 |
| BusinessRule | 422 |
| Unexpected (exception) | 500 |

**After the response started** (headers sent, e.g. an endpoint streams and then throws) there is no Problem Details body and no `GENERAL.UNEXPECTED`: the status stays the one already sent and the connection is aborted, so the client sees a broken body. The exception is logged and stored in the error log as any unexpected one, and never reaches the framework or the server, which would log its message. Client aborts and requests rejected by the framework (4xx) are not recorded. Pinned by `ExceptionHandlingTests`. Buffering responses is not done.

**Logs** of an unhandled exception have its type, the types of its inner exceptions (at most 10 in total, nearest first; the rest are omitted), stack trace, method, route pattern and trace id; never a message.

## Code naming
`<MODULE>.<ERROR>` upper snake case, defined once in `Domain/<Module>Errors.cs`:
```csharp
internal static class TenantsErrors
{
    public static readonly Error NotFound = Error.NotFound("TENANT.NOT_FOUND", "Tenant not found");
}
```
Codes are never renamed or reused once released.

## Generic codes (SharedKernel)
Defined once in `Platform.SharedKernel.Results` (`GeneralErrorCodes`, `ValidationErrorCodes`); a test keeps this table and the code in sync.

| Code | Meaning |
|---|---|
| `GENERAL.VALIDATION` | Request failed validation; see `errors`. |
| `GENERAL.UNAUTHORIZED` | Missing or invalid token. |
| `GENERAL.FORBIDDEN` | Missing permission. |
| `GENERAL.NOT_FOUND` | Route or resource not found. |
| `GENERAL.CONFLICT` | Concurrency or uniqueness conflict. |
| `GENERAL.METHOD_NOT_ALLOWED` | Route exists, HTTP method not supported (405). |
| `GENERAL.UNSUPPORTED_MEDIA_TYPE` | Request content type not supported (415). |
| `GENERAL.RATE_LIMITED` | Too many requests (429). |
| `GENERAL.UNEXPECTED` | Unhandled error; use `traceId` for support. |
| `VALIDATION.REQUIRED` | Field: value missing or empty. |
| `VALIDATION.MAX_LENGTH` | Field: value too long. |
| `VALIDATION.INVALID_FORMAT` | Field: wrong format (email, code, …). |
| `VALIDATION.OUT_OF_RANGE` | Field: value outside the allowed range. |
| `VALIDATION.INVALID` | Field: fallback when a rule has no specific code. |

Module codes are listed in each module `CLAUDE.md`; a generated catalog will replace manual lists (backlog task).

## Error log (support)
- Only **unexpected** errors (5xx, background job failures) are stored; 4xx are expected and not stored.
- Table `ops.diagnostics.error_log`: `id, occurred_at, service, trace_id, tenant_id, user_id, code, method, path, exception_type, message, stack_trace`. `occurred_at` is `timestamptz`; indexes on `trace_id` and `occurred_at`.
- `trace_id` stores the **32-character trace id**, not the full W3C id of the response (`00-<trace id>-<span id>-<flags>`): the trace id is the same in every service and in the stdout logs, so support searches by the part of the support code between the first two dashes.
- Every service creates the table at startup (`Platform.Web`, idempotent SQL under a PostgreSQL advisory lock), because the Docker init scripts only run on an empty volume. Connection string `Ops`; `Include Error Detail` is forced off. Without the connection string, or with `ops` down, the service still runs and logs a `Warning`; when the database returns, the table is created on the next write, without a restart.
- `Platform.Web` records every unhandled exception of a request (500, or after the response started) with method, path, exception type, message and stack trace. Requests aborted by the client are not recorded.
- Written asynchronously in batches through a bounded channel; if the channel is full, entries are dropped and a warning is logged to stdout (requests never wait for the log).
- Retention: **30 days**, purged daily by the Diagnostics module.
- Query: superadmin `GET /api/diagnostics/errors?traceId=…`; tenant admin sees own tenant entries without stack trace.
- Support flow: user reports support code → support searches by `traceId` → finds the error and correlated stdout logs.
