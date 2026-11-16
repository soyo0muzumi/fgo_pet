import {defineConfig} from 'vite';
import {fileURLToPath} from 'node:url';

export default defineConfig({
  base: './',
  define: {'process.env.NODE_ENV': JSON.stringify('production')},
  build: {
    outDir: 'dist-native',
    emptyOutDir: true,
    lib: {
      entry: fileURLToPath(new URL('./src/native.tsx', import.meta.url)),
      formats: ['es'],
      fileName: 'settings',
      cssFileName: 'settings',
    },
    minify: true,
    rollupOptions: {
      output: {inlineDynamicImports: true, entryFileNames: 'settings.js'},
    },
  },
});
