import { defineConfig } from 'vitest/config';
import react from '@vitejs/plugin-react';

export default defineConfig({
  plugins: [react()],
  test: {
    environment: 'jsdom',
    setupFiles: './src/setupTests.ts',
    clearMocks: true,
  },
  server: {
    port: 3000,
    host: true,
  },
  build: {
    cssCodeSplit: false,
  },
});