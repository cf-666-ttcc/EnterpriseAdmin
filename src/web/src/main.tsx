import React from 'react';
import ReactDOM from 'react-dom/client';
import { App } from './app/App';
import './index.css';

// Ensure @ant-design/pro-components SettingDrawer uses zh-CN labels regardless of OS/browser navigator.language
const globalWindow = window as Window & { g_locale?: string };
globalWindow.g_locale ??= 'zh-CN';

const rootEl = document.getElementById('root');
if (!rootEl) {
  throw new Error('Root element #root not found');
}

ReactDOM.createRoot(rootEl).render(
  <React.StrictMode>
    <App />
  </React.StrictMode>,
);
