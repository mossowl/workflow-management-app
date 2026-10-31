import { useState, type FormEvent } from "react";
import { api, refreshAntiforgeryToken } from "../api/client";
import { errorCodes, isApiError } from "../api/errors";
import type { SessionUser } from "../api/types";

/** The sign-in fields, shared by the sign-in page and the sign-in-again panel. */
export function SignInForm({ onSignedIn, submitLabel = "Sign in" }: { onSignedIn: (user: SessionUser) => void; submitLabel?: string }) {
  const [userName, setUserName] = useState("");
  const [password, setPassword] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [submitting, setSubmitting] = useState(false);

  async function submit(event: FormEvent) {
    event.preventDefault();
    setSubmitting(true);
    setError(null);
    try {
      const user = await api<SessionUser>("/api/session", { method: "POST", body: { userName, password } });
      // The token is bound to the identity, so the one fetched while signed out is now stale (KTD5).
      await refreshAntiforgeryToken();
      onSignedIn(user);
    } catch (caught) {
      setError(
        isApiError(caught) && caught.code === errorCodes.invalidCredentials
          ? "The user name or password is incorrect."
          : "Sign-in failed. Check your connection and try again.",
      );
    } finally {
      setSubmitting(false);
    }
  }

  return (
    <form onSubmit={submit} noValidate>
      {error && <p role="alert" className="error">{error}</p>}
      <div className="field">
        <label htmlFor="user-name">User name</label>
        <input id="user-name" name="userName" autoComplete="username" required value={userName} onChange={(e) => setUserName(e.target.value)} />
      </div>
      <div className="field">
        <label htmlFor="password">Password</label>
        <input id="password" name="password" type="password" autoComplete="current-password" required value={password} onChange={(e) => setPassword(e.target.value)} />
      </div>
      <button type="submit" disabled={submitting}>
        {submitting ? "Signing in…" : submitLabel}
      </button>
    </form>
  );
}
