import tailwindcss from '@tailwindcss/vite';
import react from '@vitejs/plugin-react';
import { defineConfig } from 'vitest/config';

const srcDir = decodeURIComponent(new URL('./src', import.meta.url).pathname).replace(
  /^\/([A-Za-z]:\/)/,
  '$1',
);

export default defineConfig({
  plugins: [react(), tailwindcss()],
  resolve: {
    alias: {
      '@': srcDir,
    },
  },
  server: {
    port: 5173,
    proxy: {
      '/api/v1/suppliers': {
        target: 'http://localhost:5001',
        changeOrigin: true,
      },
      '/api/v1/audit-events': {
        target: 'http://localhost:5002',
        changeOrigin: true,
      },
      '/api/v1/cases': {
        target: 'http://localhost:5002',
        changeOrigin: true,
      },
      '/proxy/supplier-health': {
        target: 'http://localhost:5001',
        changeOrigin: true,
        rewrite: () => '/api/v1/health',
      },
      '/proxy/audit-health': {
        target: 'http://localhost:5002',
        changeOrigin: true,
        rewrite: () => '/api/v1/health',
      },
    },
  },
  test: {
    environment: 'jsdom',
    globals: true,
    setupFiles: './src/test/setup.ts',
  },
});
