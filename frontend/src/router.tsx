import { createBrowserRouter, Link } from "react-router";
import { AppLayout } from "./routes/AppLayout";
import { Members } from "./routes/Members";
import { OrgHome } from "./routes/OrgHome";
import { OrgPicker } from "./routes/OrgPicker";
import { RequireSession } from "./routes/RequireSession";
import { SignIn } from "./routes/SignIn";

export const router = createBrowserRouter([
  { path: "/sign-in", element: <SignIn /> },
  {
    element: <RequireSession />,
    children: [
      { index: true, element: <OrgPicker /> },
      {
        path: "orgs/:orgId",
        element: <AppLayout />,
        children: [
          { index: true, element: <OrgHome /> },
          { path: "members", element: <Members /> },
        ],
      },
    ],
  },
  {
    path: "*",
    element: (
      <main className="narrow">
        <h1>Page not found</h1>
        <Link to="/">Go to your organizations</Link>
      </main>
    ),
  },
]);
