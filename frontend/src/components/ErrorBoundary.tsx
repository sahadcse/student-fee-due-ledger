import { Component, type ErrorInfo, type ReactNode } from 'react';

interface Props {
  children: ReactNode;
}

interface State {
  hasError: boolean;
  errorMessage: string;
}

export class ErrorBoundary extends Component<Props, State> {
  state: State = {
    hasError: false,
    errorMessage: '',
  };

  static getDerivedStateFromError(error: unknown): State {
    const message = error instanceof Error ? error.message : 'অপ্রত্যাশিত অ্যাপ্লিকেশন ত্রুটি ঘটেছে।';
    return { hasError: true, errorMessage: message };
  }

  componentDidCatch(error: Error, errorInfo: ErrorInfo) {
    console.error('UI ErrorBoundary caught error:', error, errorInfo);
  }

  private handleReload = () => {
    this.setState({ hasError: false, errorMessage: '' });
    window.location.reload();
  };

  render() {
    if (this.state.hasError) {
      return (
        <div className="min-h-screen bg-slate-50 flex items-center justify-center p-6">
          <div className="max-w-lg w-full bg-white border-2 border-red-300 rounded-lg shadow-sm p-6">
            <h1 className="text-lg font-bold text-red-700 mb-2">
              পেজ লোড করতে সমস্যা হয়েছে (Unexpected Application Error)
            </h1>
            <p className="text-sm text-slate-700 mb-4 break-words">
              {this.state.errorMessage}
            </p>
            <button
              type="button"
              onClick={this.handleReload}
              className="px-4 py-2 bg-slate-900 text-white text-sm font-medium rounded hover:bg-slate-800"
            >
              পেজ রিলোড করুন (Reload Page)
            </button>
          </div>
        </div>
      );
    }

    return this.props.children;
  }
}
