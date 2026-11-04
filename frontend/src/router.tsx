import { createBrowserRouter, Link } from "react-router";
import { AppLayout } from "./routes/AppLayout";
import { Members } from "./routes/Members";
import { NewTicket } from "./routes/tickets/NewTicket";
import { TicketDetail } from "./routes/tickets/TicketDetail";
import { TicketList } from "./routes/tickets/TicketList";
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
          { path: "", element: <TicketList />, children: [{ path: "tickets/:ticketId", element: <TicketDetail /> }] },
          { path: "tickets/new", element: <NewTicket /> },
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
