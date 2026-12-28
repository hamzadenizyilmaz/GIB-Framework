import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';
import pkg from './package.json' with { type: 'json' };

const versionFile = {
  name: 'gib-version-file',
  generateBundle() {
    this.emitFile({ type: 'asset', fileName: 'version.json', source: JSON.stringify({ version: pkg.version }) });
  },
};

export default defineConfig({
  plugins: [react(), versionFile],
  base: '/app/',
  build: {
    outDir: '../wwwroot/app',
    emptyOutDir: true,
    chunkSizeWarningLimit: 1500,
  },
  server: {
    port: 5173,
    proxy: {
      '/v3/api': 'http://localhost:5097',
      '/health': 'http://localhost:5097',
      '/preview': 'http://localhost:5097',
      '/swagger': 'http://localhost:5097',
    },
  },
});
