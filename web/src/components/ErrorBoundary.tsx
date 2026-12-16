import { Component, type ErrorInfo, type ReactNode } from 'react'
import { AlertTriangle, RotateCcw } from 'lucide-react'
import { Button } from '@/components/ui/button'

interface Props { children: ReactNode; resetKey?: string }
interface State { error: Error | null }

/** Keeps one broken page from blanking the whole portal: shows a calm message with a way back. */
export class ErrorBoundary extends Component<Props, State> {
  state: State = { error: null }

  static getDerivedStateFromError(error: Error): State {
    return { error }
  }

  componentDidCatch(error: Error, info: ErrorInfo) {
    console.error('Page error', error, info.componentStack)
  }

  componentDidUpdate(prev: Props) {
    if (prev.resetKey !== this.props.resetKey && this.state.error) this.setState({ error: null })
  }

  render() {
    if (!this.state.error) return this.props.children
    return (
      <div className="mx-auto mt-16 max-w-md rounded-xl border border-border bg-card p-6 text-center shadow-sm">
        <div className="mx-auto grid h-10 w-10 place-items-center rounded-lg bg-warning/10 text-warning">
          <AlertTriangle className="h-5 w-5" />
        </div>
        <h2 className="mt-4 text-base font-semibold">This page hit a problem</h2>
        <p className="mt-1 text-sm text-muted-foreground">Nothing was lost. Try the page again, or pick another page from the menu.</p>
        <p className="mt-3 break-words font-mono text-[11px] text-muted-foreground">{String(this.state.error.message || this.state.error).slice(0, 300)}</p>
        <Button className="mt-5" variant="outline" onClick={() => this.setState({ error: null })}>
          <RotateCcw /> Try again
        </Button>
      </div>
    )
  }
}
