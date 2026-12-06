import react from "@vitejs/plugin-react";
import { defineConfig } from "vitest/config";

// Local editing only: the dev server proxies the API so cookies stay same-origin (R1).
// Deployed builds are served by the ASP.NET Core app itself.
const apiTarget = process.env.VITE_API_PROXY_TARGET ?? "http://localhost:8080";

export default defineConfig({
  plugins: [react()],
  server: {
    proxy: {
      "/api": apiTarget,
      "/health": apiTarget,
    },
  },
  test: {
    environment: "jsdom",
  },
});
