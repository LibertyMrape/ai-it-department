import { useState, type FormEvent } from 'react'
import { toast } from 'sonner'
import { KeyRound, Lock, Trash2, UserPlus } from 'lucide-react'
import { del, post, put } from '@/lib/api'
import { useApi } from '@/lib/hooks'
import { useAuth } from '@/lib/auth'
import { fmtDate } from '@/lib/utils'
import type { Role } from '@/lib/types'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { Input, NativeSelect } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Badge } from '@/components/ui/badge'
import { Table, TBody, TD, TH, THead, TR } from '@/components/ui/table'
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { ErrorNote, Loading, PageHeader, roleName } from '@/components/common'

interface Member { id: string; fullName: string; email: string; role: Role; createdAt: string; lockedOut: boolean }

export function TeamPage() {
  const { me } = useAuth()
  const owner = me?.role === 'Owner'
  const team = useApi<Member[]>('/api/org/team')
  const [form, setForm] = useState({ fullName: '', email: '', role: 'Member' })
  const [error, setError] = useState<string | null>(null)
  const [secret, setSecret] = useState<{ who: string; password: string; note: string } | null>(null)

  async function add(e: FormEvent) {
    e.preventDefault()
    setError(null)
    try {
      const r = await post<{ temporaryPassword: string; note: string }>('/api/org/team', form)
      setSecret({ who: form.fullName, password: r.temporaryPassword, note: r.note })
      setForm({ fullName: '', email: '', role: 'Member' })
      void team.reload()
    } catch (err) {
      setError((err as Error).message)
    }
  }

  async function changeRole(m: Member, role: string) {
    try {
      await put(`/api/org/team/${m.id}/role`, { role })
      toast.success(`${m.fullName} is now ${roleName(role)}.`)
      void team.reload()
    } catch (err) {
      toast.error((err as Error).message)
    }
  }

  async function reset(m: Member) {
    if (!confirm(`Make a new temporary password for ${m.fullName}? Their old password stops working.`)) return
    try {
      const r = await post<{ temporaryPassword: string; note: string }>(`/api/org/team/${m.id}/reset-password`)
      setSecret({ who: m.fullName, password: r.temporaryPassword, note: r.note })
      void team.reload()
    } catch (err) {
      toast.error((err as Error).message)
    }
  }

  async function remove(m: Member) {
    if (!confirm(`Remove ${m.fullName}? They can no longer sign in.`)) return
    try {
      await del(`/api/org/team/${m.id}`)
      void team.reload()
    } catch (err) {
      toast.error((err as Error).message)
    }
  }

  return (
    <>
      <PageHeader title="Team" description="Staff can ask IT and run safe fixes. IT approvers approve fixes that need admin rights and see the audit log. Owners also manage the team, billing and data." />
      {owner && (
        <Card className="mb-6">
          <CardHeader><CardTitle>Add a person</CardTitle></CardHeader>
          <CardContent>
            <ErrorNote error={error} />
            <form onSubmit={add} className="grid gap-3 md:grid-cols-[1fr_1fr_160px_auto] md:items-end">
              <Field label="Full name"><Input required value={form.fullName} onChange={(e) => setForm({ ...form, fullName: e.target.value })} /></Field>
              <Field label="Email"><Input type="email" required value={form.email} onChange={(e) => setForm({ ...form, email: e.target.value })} /></Field>
              <Field label="Role">
                <NativeSelect value={form.role} onChange={(e) => setForm({ ...form, role: e.target.value })}>
                  <option value="Member">Staff</option>
                  <option value="ItApprover">IT approver</option>
                  <option value="Owner">Owner</option>
                </NativeSelect>
              </Field>
              <Button type="submit"><UserPlus /> Add</Button>
            </form>
          </CardContent>
        </Card>
      )}
      <Card>
        <CardHeader>
          <CardTitle>People</CardTitle>
          <CardDescription>{team.data ? `${team.data.length} ${team.data.length === 1 ? 'person has' : 'people have'} access to this practice.` : 'Everyone with access to this practice.'}</CardDescription>
        </CardHeader>
        <CardContent>
          {team.loading && !team.data ? <Loading /> : (
            <Table>
              <THead><TR><TH>Name</TH><TH>Role</TH><TH>Added</TH><TH /></TR></THead>
              <TBody>
                {team.data?.map((m) => (
                  <TR key={m.id}>
                    <TD>
                      <p className="font-medium">{m.fullName} {m.id === me?.id && <span className="text-xs text-muted-foreground">(you)</span>}</p>
                      <p className="text-xs text-muted-foreground">{m.email}</p>
                    </TD>
                    <TD>
                      {owner && m.id !== me?.id ? (
                        <NativeSelect className="h-8 w-36" value={m.role} onChange={(e) => changeRole(m, e.target.value)} aria-label={`Role for ${m.fullName}`}>
                          <option value="Member">Staff</option>
                          <option value="ItApprover">IT approver</option>
                          <option value="Owner">Owner</option>
                        </NativeSelect>
                      ) : (
                        <Badge variant="secondary">{roleName(m.role)}</Badge>
                      )}
                      {m.lockedOut && <Badge variant="destructive" className="ml-2"><Lock className="h-3 w-3" /> Locked</Badge>}
                    </TD>
                    <TD className="text-muted-foreground">{fmtDate(m.createdAt)}</TD>
                    <TD className="text-right">
                      {m.id !== me?.id && (
                        <>
                          <Button size="sm" variant="ghost" onClick={() => reset(m)}><KeyRound /> Reset password</Button>
                          {owner && <Button size="icon" variant="ghost" onClick={() => remove(m)} aria-label={`Remove ${m.fullName}`}><Trash2 /></Button>}
                        </>
                      )}
                    </TD>
                  </TR>
                ))}
              </TBody>
            </Table>
          )}
        </CardContent>
      </Card>

      <Dialog open={!!secret} onOpenChange={(v) => !v && setSecret(null)}>
        <DialogContent>
          <DialogHeader>
            <DialogTitle>Temporary password for {secret?.who}</DialogTitle>
            <DialogDescription>{secret?.note}</DialogDescription>
          </DialogHeader>
          <code className="select-all rounded-lg bg-sidebar p-4 text-center font-mono text-lg text-white">{secret?.password}</code>
        </DialogContent>
      </Dialog>
    </>
  )
}
