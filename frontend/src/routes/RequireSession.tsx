import { useQueryClient } from "@tanstack/react-query";
import { useEffect, useState } from "react";
import { Navigate, Outlet, useLocation, useNavigate } from "react-router";
import { apiEvents, subscribe } from "../api/events";
import { queryKeys, startSession, useSessionUser } from "../api/queries";
import { RetryableError } from "../components/RetryableError";
import { SignInForm } from "../components/SignInForm";
import { useFocusOnMount } from "../components/useFocusOnMount";

/**
 * The signed-in area. Without a session it sends the user to sign in and back. When a session ends mid-use (any
 * 401), it keeps the current screen mounted and shows a sign-in-again panel, so the URL and any input survive (R18).
 */
export function RequireSession() {
  const session = useSessionUser();
  const location = useLocation();
  const [expired, setExpired] = useState(false);

  useEffect(() => subscribe(apiEvents.unauthorized, () => setExpired(true)), []);

  if (session.isPending) {
    return <p className="loading">Loading…</p>;
  }
  if (session.isError) {
    return <RetryableError error={session.error} onRetry={() => session.refetch()} what="your session" />;
  }
  if (!session.data) {
    return <Navigate to={`/sign-in?returnUrl=${encodeURIComponent(location.pathname + location.search)}`} replace />;
  }
  return (
    <>
      {expired && <SignInAgainPanel previousUserId={session.data.id} onDone={() => setExpired(false)} />}
      <Outlet />
    </>
  );
}

function SignInAgainPanel({ previousUserId, onDone }: { previousUserId: string; onDone: () => void }) {
  const queryClient = useQueryClient();
  const navigate = useNavigate();
  const heading = useFocusOnMount<HTMLHeadingElement>();

  return (
    <section className="panel" aria-labelledby="sign-in-again-heading">
      <h2 id="sign-in-again-heading" tabIndex={-1} ref={heading}>
        Your session has ended
      </h2>
      <p>Sign in again to continue where you left off.</p>
      <SignInForm
        submitLabel="Sign in again"
        onSignedIn={(user) => {
          onDone();
          if (user.id === previousUserId) {
            queryClient.setQueryData(queryKeys.session, user);
            void queryClient.invalidateQueries();
          } else {
            // A different person signed in: nothing of the previous user's may remain on screen.
            startSession(queryClient, user);
            navigate("/", { replace: true });
          }
        }}
      />
    </section>
  );
}
