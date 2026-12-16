import { cn } from '@/lib/utils'

/** The Vaultline mark: a shield in the accent colour. */
export function Logo({ className }: { className?: string }) {
  return (
    <div className={cn('grid h-9 w-9 shrink-0 place-items-center rounded-lg bg-accent text-accent-foreground', className)} aria-hidden>
      <svg viewBox="0 0 24 24" className="h-5 w-5" fill="none" stroke="currentColor" strokeWidth={2} strokeLinecap="round" strokeLinejoin="round">
        <path d="M12 3 4.5 6v5.5c0 4.6 3.2 8.4 7.5 9.5 4.3-1.1 7.5-4.9 7.5-9.5V6L12 3Z" />
        <path d="m8.8 12.2 2.2 2.2 4.4-4.6" />
      </svg>
    </div>
  )
}
