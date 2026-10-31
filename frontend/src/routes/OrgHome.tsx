import { useOutletContext } from "react-router";
import type { Organization } from "../api/types";

/** The organization's landing page. The ticket list replaces this body in M3 (U10). */
export function OrgHome() {
  const org = useOutletContext<Organization>();
  return (
    <>
      <h1>{org.name} tickets</h1>
      <p>The ticket list is not available yet.</p>
    </>
  );
}
