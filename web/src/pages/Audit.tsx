import { useState } from 'react'
import { useApi } from '@/lib/hooks'
import { fmtDate } from '@/lib/utils'
import type { AuditEntry } from '@/lib/types'
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { Input } from '@/components/ui/input'
import { Badge } from '@/components/ui/badge'
import { Table, TBody, TD, TH, THead, TR } from '@/components/ui/table'
import { Empty, ErrorNote, Loading, PageHeader } from '@/components/common'

const tone = (action: string) =>
  /suspicious|failed|locked|blocked|rejected/.test(action) ? 'destructive' : /approved|signed-in|resolved/.test(action) ? 'success' : 'secondary'

const actionNames: Record<string, string> = {
  'alert.notified': 'Alert sent', 'alert.resolved': 'Alert resolved', 'alert.test': 'Test alert', 'assistant.asked': 'Asked the AI assistant',
  'auth.blocked-offsite': 'Blocked: off the office network', 'auth.failed': 'Sign-in failed', 'auth.locked-out': 'Account locked', 'auth.password-changed': 'Password changed',
  'auth.signed-in': 'Signed in', 'billing.plan-requested': 'Plan change asked', 'billing.subscription-changed': 'Plan changed', 'compliance.updated': 'Checklist updated',
  'fix.approved': 'Fix approved', 'fix.cancelled': 'Fix cancelled', 'fix.completed': 'Fix finished', 'fix.requested': 'Fix requested', 'fix.undo-requested': 'Fix undo asked',
  'help.asked': 'Asked IT', 'help.closed': 'Help request closed', 'help.suspicious': 'Suspicious repeat', 'office.added': 'Office added', 'office.removed': 'Office removed',
  'office.token-rotated': 'Agent key replaced', 'org.created': 'Practice created', 'org.exported': 'Data exported', 'org.settings-changed': 'Settings changed',
  'report.quarterly': 'Quarterly report opened', 'site.added': 'Website added', 'site.removed': 'Website removed', 'site.scanned': 'Website checked',
  'team.added': 'Person added', 'team.password-reset': 'Password reset', 'team.removed': 'Person removed', 'team.role-changed': 'Role changed', 'whatsapp.inbound': 'WhatsApp message',
}
const actionName = (a: string) => actionNames[a] ?? a.replace(/[.-]/g, ' ').replace(/^\w/, (c) => c.toUpperCase())

export function AuditPage() {
  const [filter, setFilter] = useState('')
  const { data, error, loading } = useApi<AuditEntry[]>('/api/org/audit?limit=500')
  const f = filter.trim().toLowerCase()
  const rows = (data ?? []).filter((r) => !f || `${r.actor} ${r.action} ${actionName(r.action)} ${r.detail}`.toLowerCase().includes(f))
  return (
    <>
      <PageHeader title="Audit log" description="Every sign-in, setting change, fix, approval and help request, with who did it and from which address. Entries cannot be edited." />
      <ErrorNote error={error} />
      <Card>
        <CardHeader className="flex-row flex-wrap items-center justify-between gap-3">
          <div className="space-y-1.5">
            <CardTitle>Activity</CardTitle>
            <CardDescription>{data ? `${rows.length} of ${data.length} entries` : 'Newest first.'}</CardDescription>
          </div>
          <Input className="w-full max-w-xs" placeholder="Filter by person, action or detail" value={filter} onChange={(e) => setFilter(e.target.value)} aria-label="Filter the audit log" />
        </CardHeader>
        <CardContent>
          {loading && !data ? <Loading /> : rows.length === 0 ? <Empty>Nothing matches.</Empty> : (
            <Table>
              <THead><TR><TH>When</TH><TH>Who</TH><TH>Action</TH><TH>Detail</TH><TH>Address</TH></TR></THead>
              <TBody>
                {rows.map((r) => (
                  <TR key={r.id}>
                    <TD className="whitespace-nowrap text-muted-foreground">{fmtDate(r.createdAt)}</TD>
                    <TD className="whitespace-nowrap font-medium">{r.actor === 'system' ? 'Vaultline' : r.actor}</TD>
                    <TD className="whitespace-nowrap"><Badge variant={tone(r.action)} title={r.action}>{actionName(r.action)}</Badge></TD>
                    <TD className="max-w-md text-muted-foreground">{r.detail}</TD>
                    <TD className="font-mono text-xs text-muted-foreground">{r.ip}</TD>
                  </TR>
                ))}
              </TBody>
            </Table>
          )}
        </CardContent>
      </Card>
    </>
  )
}
