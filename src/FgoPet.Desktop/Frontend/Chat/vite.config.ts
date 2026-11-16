import { defineConfig } from "vite";

export default defineConfig({
  base: "./",
  cacheDir: ".vite",
  build: {
    outDir: "dist",
    emptyOutDir: true,
    rollupOptions: {
      output: {
        entryFileNames: "assets/react-chat-[hash].js",
        chunkFileNames: "assets/[name]-[hash].js",
        assetFileNames: "assets/react-chat-[hash][extname]",
        manualChunks(id) {
          const normalized = id.replace(/\\/g, "/");
          if (normalized.includes("/node_modules/motion/") || normalized.includes("/node_modules/framer-motion/")) {
            return "vendor-motion";
          }
          if (normalized.includes("/node_modules/react/") || normalized.includes("/node_modules/react-dom/") || normalized.includes("/node_modules/scheduler/")) {
            return "vendor-react";
          }
          if (normalized.includes("/node_modules/lucide-react/")) {
            return "vendor-icons";
          }
          if (normalized.includes("/node_modules/")) {
            return "vendor-misc";
          }
        },
      },
    },
  },
});
