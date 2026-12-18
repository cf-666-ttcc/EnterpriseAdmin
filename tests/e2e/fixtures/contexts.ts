import {
  test as base, type APIRequestContext, type BrowserContext, type BrowserContextOptions,
} from '@playwright/test';

interface TestContexts {
  newBrowserContext(options?: BrowserContextOptions): Promise<BrowserContext>;
  newRequestContext(): Promise<APIRequestContext>;
}

export const test = base.extend<{ contexts: TestContexts }>({
  contexts: async ({ browser, playwright }, use) => {
    const disposers: Array<() => Promise<void>> = [];
    await use({
      newBrowserContext: async options => {
        const context = await browser.newContext(options);
        disposers.push(() => context.close());
        return context;
      },
      newRequestContext: async () => {
        const context = await playwright.request.newContext();
        disposers.push(() => context.dispose());
        return context;
      },
    });

    // 在结果已知后清理，让 retain-on-failure 丢弃通过用例的临时 trace。
    const results = await Promise.allSettled(disposers.map(dispose => dispose()));
    const errors = results.filter(result => result.status === 'rejected').map(result => result.reason);
    if (errors.length) throw new AggregateError(errors, 'Failed to dispose Playwright test contexts.');
  },
});
