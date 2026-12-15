import React from 'react';
import { Button, Result, Space } from 'antd';

interface ErrorBoundaryProps {
  children: React.ReactNode;
  /** When resetKey changes (e.g. route navigation), automatically clears the error state. */
  resetKey?: string;
  onNavigateHome?: () => void;
}

interface ErrorBoundaryState {
  hasError: boolean;
  errorMessage: string;
  prevResetKey?: string;
}

export class ErrorBoundary extends React.Component<ErrorBoundaryProps, ErrorBoundaryState> {
  constructor(props: ErrorBoundaryProps) {
    super(props);
    this.state = { hasError: false, errorMessage: '', prevResetKey: props.resetKey };
  }

  static getDerivedStateFromError(error: Error): Partial<ErrorBoundaryState> {
    return {
      hasError: true,
      errorMessage: error.message || '页面渲染发生未知错误',
    };
  }

  static getDerivedStateFromProps(
    props: ErrorBoundaryProps,
    state: ErrorBoundaryState,
  ): Partial<ErrorBoundaryState> | null {
    if (props.resetKey !== state.prevResetKey) {
      return {
        hasError: false,
        errorMessage: '',
        prevResetKey: props.resetKey,
      };
    }
    return null;
  }

  componentDidCatch(error: Error, info: React.ErrorInfo): void {
    console.error('[ErrorBoundary]', error, info.componentStack);
  }

  handleRetry = (): void => {
    this.setState({ hasError: false, errorMessage: '' });
  };

  handleReload = (): void => {
    this.setState({ hasError: false, errorMessage: '' });
    window.location.reload();
  };

  render(): React.ReactNode {
    if (this.state.hasError) {
      return (
        <div style={{ padding: '48px 16px' }}>
          <Result
            status="error"
            title="页面发生异常"
            subTitle={this.state.errorMessage}
            extra={
              <Space wrap>
                <Button type="primary" onClick={this.handleRetry}>
                  重新渲染
                </Button>
                {this.props.onNavigateHome && (
                  <Button
                    onClick={() => {
                      this.setState({ hasError: false, errorMessage: '' });
                      this.props.onNavigateHome?.();
                    }}
                  >
                    返回工作台
                  </Button>
                )}
                <Button onClick={this.handleReload}>刷新页面</Button>
              </Space>
            }
          />
        </div>
      );
    }
    return this.props.children;
  }
}
