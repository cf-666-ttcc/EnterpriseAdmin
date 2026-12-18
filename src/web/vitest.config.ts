import path from 'node:path';
import react from '@vitejs/plugin-react';
import { defineConfig } from 'vitest/config';

export default defineConfig({
  plugins: [react()],
  resolve: {
    alias: {
      '@feature-registry': path.resolve(import.meta.dirname, 'src/app/router/features.full.ts'),
      '@openapi-schema': path.resolve(import.meta.dirname, 'src/api/openapi.generated.ts'),
      '@': path.resolve(import.meta.dirname, 'src'),
    },
  },
  test: {
    environment: 'jsdom',
    setupFiles: ['./test/setup.ts'],
    include: ['test/**/*.test.{ts,tsx}'],
    globals: false,
    css: false,
    testTimeout: 15000,
  },
});
