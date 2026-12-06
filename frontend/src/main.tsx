import { QueryClientProvider } from "@tanstack/react-query";
import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import { RouterProvider } from "react-router/dom";
import { createQueryClient } from "./api/queries";
import { StatusRegionProvider } from "./components/StatusRegion";
import "./index.css";
import { router } from "./router";

const queryClient = createQueryClient();

createRoot(document.getElementById("root")!).render(
  <StrictMode>
    <QueryClientProvider client={queryClient}>
      <StatusRegionProvider>
        <RouterProvider router={router} />
      </StatusRegionProvider>
    </QueryClientProvider>
  </StrictMode>,
);
