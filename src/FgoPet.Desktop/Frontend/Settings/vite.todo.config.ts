import {defineConfig} from 'vite';
import {fileURLToPath} from 'node:url';

export default defineConfig({
  base: './',
  define: {'process.env.NODE_ENV': JSON.stringify('production')},
  build: {
    outDir: 'dist-todo',
    emptyOutDir: true,
    assetsInlineLimit: 100000,
    lib: {
      entry: fileURLToPath(new URL('./src/todo-native.tsx', import.meta.url)),
      formats: ['es'],
      fileName: 'todo-astryx',
      cssFileName: 'todo-astryx',
    },
    minify: true,
    rollupOptions: {
      output: {inlineDynamicImports: true, entryFileNames: 'todo-astryx.js'},
    },
  },
});
