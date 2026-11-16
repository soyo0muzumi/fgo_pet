import {defineConfig} from 'vite';

export default defineConfig({
  base: './',
  cacheDir: '.vite',
  build: {
    outDir: 'dist',
    emptyOutDir: true,
    rollupOptions: {
      output: {
        entryFileNames: 'assets/settings-[hash].js',
        assetFileNames: 'assets/settings-[hash][extname]',
      },
    },
  },
});
