export function summarizeResults(report) {
  const counts = {
    total: 0, firstPass: 0, retryPass: 0, failed: 0, skipped: 0,
    notRun: 0, expectedFailure: 0, retryAttempts: 0, errors: report.errors.length,
  };
  const tests = [];
  const suites = [...report.suites];
  while (suites.length) {
    const suite = suites.shift();
    suites.push(...(suite.suites ?? []));
    for (const spec of suite.specs ?? []) {
      for (const test of spec.tests) {
        counts.total++;
        counts.retryAttempts += test.results.filter(result => result.retry > 0).length;
        let outcome;
        if (!test.results.length || test.results.some(result => result.status === 'interrupted')) {
          outcome = 'notRun';
        } else if (test.status === 'skipped') {
          outcome = 'skipped';
        } else if (test.status === 'flaky') {
          outcome = 'retryPass';
        } else if (test.status === 'unexpected') {
          outcome = 'failed';
        } else if (test.expectedStatus === 'failed') {
          outcome = 'expectedFailure';
        } else if (test.results.length === 1 && test.results[0].retry === 0 && test.results[0].status === 'passed') {
          outcome = 'firstPass';
        } else {
          outcome = 'failed';
        }
        counts[outcome]++;
        tests.push({
          file: spec.file, line: spec.line, title: spec.title, project: test.projectName,
          outcome, annotations: test.annotations,
          attempts: test.results.map(result => ({
            retry: result.retry, status: result.status, durationMs: result.duration,
            errors: result.errors.map(error => error.message?.split('\n')[0]),
          })),
        });
      }
    }
  }
  return { ...counts, durationMs: report.stats.duration, tests };
}

export function isFirstPassRun(summary, exitCode) {
  return exitCode === 0 && summary.total > 0 && summary.firstPass === summary.total
    && summary.retryAttempts === 0 && summary.errors === 0;
}
