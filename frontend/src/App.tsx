import { useEffect, useState } from "react";

type Health = { state: "checking" } | { state: "ready" } | { state: "unavailable"; requestId?: string };

/** M1 shell: proves the built SPA reaches the health-checked API on its own origin. */
export function App() {
  const [health, setHealth] = useState<Health>({ state: "checking" });

  useEffect(() => {
    const controller = new AbortController();
    checkReady(controller.signal).then(setHealth, (error: unknown) => {
      if (!controller.signal.aborted) {
        console.error(error);
        setHealth({ state: "unavailable" });
      }
    });
    return () => controller.abort();
  }, []);

  return (
    <main>
      <h1>Workflow</h1>
      <p role="status">{describe(health)}</p>
    </main>
  );
}

async function checkReady(signal: AbortSignal): Promise<Health> {
  const response = await fetch("/health/ready", { signal });
  if (response.ok) {
    return { state: "ready" };
  }
  const problem = (await response.json().catch(() => ({}))) as { requestId?: string };
  return { state: "unavailable", requestId: problem.requestId };
}

function describe(health: Health): string {
  switch (health.state) {
    case "checking":
      return "Checking the API…";
    case "ready":
      return "API ready";
    case "unavailable":
      return health.requestId ? `API unavailable (request ${health.requestId})` : "API unavailable";
  }
}
