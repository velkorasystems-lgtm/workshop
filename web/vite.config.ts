import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";

export default defineConfig({
  plugins: [react()],
  server: {
    host: true,
    allowedHosts: [".localhost"],
    proxy: { "/api": { target: "http://localhost:5080", changeOrigin: false } },
  },
  build: { outDir: "../src/Velkora.Workshop.Api/wwwroot", emptyOutDir: true, sourcemap: false },
});
