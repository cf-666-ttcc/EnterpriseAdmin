import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';
import path from 'node:path';

const edition = process.env.VITE_EDITION === 'framework' ? 'framework' : 'full';
const featureRegistryFile =
  edition === 'framework' ? 'src/app/router/features.core.ts' : 'src/app/router/features.full.ts';
const openApiSchemaFile =
  edition === 'framework'
    ? 'src/api/openapi.framework.generated.ts'
    : 'src/api/openapi.generated.ts';

export default defineConfig({
  plugins: [react()],
  resolve: {
    alias: {
      '@feature-registry': path.resolve(import.meta.dirname, featureRegistryFile),
      '@openapi-schema': path.resolve(import.meta.dirname, openApiSchemaFile),
      '@': path.resolve(import.meta.dirname, 'src'),
    },
  },
  server: {
    port: 5173,
    proxy: {
      '/api': {
        target: process.env.VITE_API_TARGET || 'http://localhost:5010',
        changeOrigin: true,
        secure: false,
      },
      '/hubs': {
        target: process.env.VITE_API_TARGET || 'http://localhost:5010',
        changeOrigin: true,
        secure: false,
        ws: true,
      },
      '/health': {
        target: process.env.VITE_API_TARGET || 'http://localhost:5010',
        changeOrigin: true,
        secure: false,
      },
      '/hangfire': {
        target: process.env.VITE_API_TARGET || 'http://localhost:5010',
        changeOrigin: true,
        secure: false,
      },
    },
  },
  build: {
    outDir: edition === 'framework' ? 'dist-framework' : 'dist',
    sourcemap: false,
    chunkSizeWarningLimit: 1200,
    rolldownOptions: {
      output: {
        codeSplitting: {
          groups: [
            {
              name: 'vendor-react',
              test: /node_modules[\\/](react|react-dom|react-router|@tanstack[\\/]react-query|i18next|react-i18next|dayjs|scheduler|use-sync-external-store)/,
              priority: 30,
            },
            {
              name: 'vendor-antd',
              // Keep ProComponents and rc internals out so lazy feature chunks do not force
              // every admin component into the initial Ant Design vendor download.
              test: /node_modules[\\/]antd[\\/]/,
              priority: 20,
            },
            {
              name: 'vendor-dnd',
              test: /node_modules[\\/]@dnd-kit/,
              priority: 20,
            },
            {
              name: 'vendor-assistant-ui',
              test: /node_modules[\\/](@assistant-ui|assistant-stream|react-markdown|remark-|rehype-|unified|mdast-|micromark)/,
              priority: 25,
            },
          ],
        },
      },
    },
  },
});
