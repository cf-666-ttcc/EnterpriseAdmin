export function formatOperatorExpr(op: string, threshold: number, unit: string): string {
  const symbol =
    op === 'gt'
      ? '>'
      : op === 'gte'
        ? '>='
        : op === 'lt'
          ? '<'
          : op === 'lte'
            ? '<='
            : op === 'eq'
              ? '='
              : op;
  return `${symbol} ${threshold}${unit ? ` ${unit}` : ''}`;
}
