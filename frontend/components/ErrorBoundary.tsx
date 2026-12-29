'use client';
import { Component, ReactNode } from 'react';

interface Props { children: ReactNode; fallback?: ReactNode; }
interface State { hasError: boolean; error?: Error; }

export class ErrorBoundary extends Component<Props, State> {
  state: State = { hasError: false };

  static getDerivedStateFromError(error: Error): State {
    return { hasError: true, error };
  }

  render() {
    if (this.state.hasError) {
      return this.props.fallback ?? (
        <div className="flex flex-col items-center justify-center min-h-[200px] gap-4 text-center p-6">
          <div className="text-4xl">⚠️</div>
          <h2 className="text-sw-text font-bold">משהו השתבש</h2>
          <p className="text-sw-muted text-sm">{this.state.error?.message}</p>
          <button
            className="px-4 py-2 bg-sw-green text-sw-navy rounded-xl font-bold text-sm"
            onClick={() => this.setState({ hasError: false })}
          >
            נסה שוב
          </button>
        </div>
      );
    }
    return this.props.children;
  }
}
