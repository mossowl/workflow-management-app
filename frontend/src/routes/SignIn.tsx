import { useQueryClient } from "@tanstack/react-query";
import { Navigate, useNavigate, useSearchParams } from "react-router";
import { safeReturnUrl } from "../api/client";
import { queryKeys, useSessionUser } from "../api/queries";
import { SignInForm } from "../components/SignInForm";

export function SignIn() {
  const [params] = useSearchParams();
  const returnUrl = safeReturnUrl(params.get("returnUrl"));
  const session = useSessionUser();
  const queryClient = useQueryClient();
  const navigate = useNavigate();

  if (session.data) {
    return <Navigate to={returnUrl} replace />;
  }
  return (
    <main className="narrow">
      <h1>Sign in to Workflow</h1>
      <SignInForm
        onSignedIn={(user) => {
          // Nothing cached by a previous user may survive into this session.
          queryClient.clear();
          queryClient.setQueryData(queryKeys.session, user);
          navigate(returnUrl, { replace: true });
        }}
      />
    </main>
  );
}
