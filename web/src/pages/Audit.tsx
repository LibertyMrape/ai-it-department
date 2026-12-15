import { useState } from 'react'
import { useApi } from '@/lib/hooks'
import { fmtDate } from '@/lib/utils'
import type { AuditEntry } from '@/lib/types'
import { Card, CardContent } from '@/components/ui/card'
import { Input } from '@/components/ui/input'
import { Badge } from '@/components/ui/badge'
import { Table, TBody, TD, TH, THead, TR } from '@/components/ui/table'
import { Empty, ErrorNote, Loading, PageHeader } from '@/components/common'

const tone = (action: string) =>
  /suspicious|failed|locked|blocked|rejected/.test(action) ? 'destructive' : /approved|signed-in|resolved/.test(action) ? 'success' : 'secondary'

export function AuditPage() {
  const [filter, setFilter] = useState('')
  const { data, error, loading } = useApi<AuditEntry[]>('/api/org/audit?limit=500')
  const f = filter.trim().toLowerCase()
  const rows = (data ?? []).filter((r) => !f || `${r.actor} ${r.action} ${r.detail}`.toLowerCase().includes(f))
  return (
    <>
      <PageHeader title="Audit log" description="Every sign-in, setting change, fix, approval and help request, with who did it and from which address. Entries cannot be edited." />
      <Input className="mb-4 max-w-sm" placeholder="Filter by person, action or detail" value={filter} onChange={(e) => setFilter(e.target.value)} />
      <ErrorNote error={error} />
      <Card>
        <CardContent className="pt-5">
          {loading && !data ? <Loading /> : rows.length === 0 ? <Empty>Nothing matches.</Empty> : (
            <Table>
              <THead><TR><TH>When</TH><TH>Who</TH><TH>Action</TH><TH>Detail</TH><TH>Address</TH></TR></THead>
              <TBody>
                {rows.map((r) => (
                  <TR key={r.id}>
                    <TD className="whitespace-nowrap text-xs text-muted-foreground">{fmtDate(r.createdAt)}</TD>
                    <TD className="whitespace-nowrap">{r.actor}</TD>
                    <TD><Badge variant={tone(r.action)}>{r.action}</Badge></TD>
                    <TD className="max-w-md text-xs">{r.detail}</TD>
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
