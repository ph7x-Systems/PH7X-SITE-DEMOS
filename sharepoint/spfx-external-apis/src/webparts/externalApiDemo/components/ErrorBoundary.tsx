import * as React from 'react';
import { MessageBar, MessageBarButton, MessageBarType } from '@fluentui/react';

export interface IErrorBoundaryProps {
  onError: (error: Error) => void;
  children?: React.ReactNode;
}

interface IErrorBoundaryState {
  failed: boolean;
}

// #region error-boundary
/**
 * A rendering bug in this web part stays in this web part: the rest of the page keeps working, the
 * reader sees a sentence instead of a blank zone, and the error reaches the log.
 */
export default class ErrorBoundary extends React.Component<IErrorBoundaryProps, IErrorBoundaryState> {
  public state: IErrorBoundaryState = { failed: false };

  public static getDerivedStateFromError(): IErrorBoundaryState {
    return { failed: true };
  }

  public componentDidCatch(error: Error): void {
    this.props.onError(error);
  }

  public render(): React.ReactNode {
    if (this.state.failed) {
      return (
        <MessageBar messageBarType={MessageBarType.error} isMultiline
          actions={<MessageBarButton onClick={() => this.setState({ failed: false })}>Reload</MessageBarButton>}>
          This web part stopped working. The rest of the page is not affected.
        </MessageBar>
      );
    }
    return this.props.children;
  }
}
// #endregion
