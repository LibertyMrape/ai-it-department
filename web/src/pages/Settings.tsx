import { useEffect, useState, type FormEvent } from 'react'
import { useNavigate } from 'react-router-dom'
import { toast } from 'sonner'
import { Download, MapPin, Save, Send, Trash2 } from 'lucide-react'
import { post, put } from '@/lib/api'
import { useApi } from '@/lib/hooks'
import { useAuth } from '@/lib/auth'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { Input, Textarea } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Switch } from '@/components/ui/switch'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { ErrorNote, Loading, PageHeader } from '@/components/common'

interface Profile {
  name: string; sector: string; staffCount: number; alertEmail?: string; alertWhatsApp?: string; emailAlerts: boolean; whatsAppAlerts: boolean
  whatsAppIncluded: boolean; restrictStaffToPremises: boolean; restrictApproversToPremises: boolean; allowedNetworks: string
  repeatThreshold: number; repeatWindowMinutes: number; yourAddress?: string
}

function PasswordCard() {
  const [current, setCurrent] = useState('')
  const [next, setNext] = useState('')
  const [error, setError] = useState<string | null>(null)
  async function submit(e: FormEvent) {
    e.preventDefault()
    setError(null)
    try {
      await post('/api/auth/change-password', { currentPassword: current, newPassword: next })
      setCurrent('')
      setNext('')
      toast.success('Password changed.')
    } catch (err) {
      setError((err as Error).message)
    }
  }
  return (
    <Card>
      <CardHeader><CardTitle>Your password</CardTitle><CardDescription>Change the temporary password you were given.</CardDescription></CardHeader>
      <CardContent>
        <ErrorNote error={error} />
        <form onSubmit={submit} className="grid gap-3 sm:grid-cols-[1fr_1fr_auto] sm:items-end">
          <Field label="Current password"><Input type="password" autoComplete="current-password" required value={current} onChange={(e) => setCurrent(e.target.value)} /></Field>
          <Field label="New password"><Input type="password" autoComplete="new-password" required minLength={10} value={next} onChange={(e) => setNext(e.target.value)} /></Field>
          <Button type="submit">Change</Button>
        </form>
      </CardContent>
    </Card>
  )
}

export function SettingsPage() {
  const { me, refresh } = useAuth()
  const navigate = useNavigate()
  const owner = me?.role === 'Owner'
  const { data, error, loading } = useApi<Profile>(owner ? '/api/org/profile' : null)
  const [p, setP] = useState<Profile | null>(null)
  const [saveError, setSaveError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const [testing, setTesting] = useState(false)
  const [deleting, setDeleting] = useState(false)
  const [confirmName, setConfirmName] = useState('')
  useEffect(() => {
    if (data) setP(data)
  }, [data])

  async function save(e: FormEvent) {
    e.preventDefault()
    if (!p) return
    setBusy(true)
    setSaveError(null)
    try {
      await put('/api/org/profile', { ...p, alertEmail: p.alertEmail || null, alertWhatsApp: p.alertWhatsApp || null })
      toast.success('Settings saved.')
      void refresh()
    } catch (err) {
      setSaveError((err as Error).message)
    } finally {
      setBusy(false)
    }
  }

  async function sendTest() {
    setTesting(true)
    try {
      const results = await post<{ channel: string; configured: boolean; sent: boolean; message: string }[]>('/api/org/alerts/test')
      for (const r of results) {
        const name = r.channel === 'whatsapp' ? 'WhatsApp' : 'Email'
        if (r.sent) toast.success(`${name}: ${r.message}`)
        else toast.error(`${name}: ${r.message}`, { duration: 12000 })
      }
    } catch (err) {
      toast.error((err as Error).message)
    } finally {
      setTesting(false)
    }
  }

  async function deleteOrg() {
    try {
      await post('/api/org/delete', { confirmName })
      toast.success('Your practice and all its data were deleted.')
      await refresh()
      navigate('/login')
    } catch (err) {
      toast.error((err as Error).message)
    }
  }

  const set = <K extends keyof Profile>(k: K, v: Profile[K]) => p && setP({ ...p, [k]: v })

  return (
    <>
      <PageHeader title="Settings" description="Your practice details, where alerts go, who can sign in from where, and your own password." />
      <div className="grid gap-6">
        {owner && (loading && !p ? <Loading /> : p ? (
          <form onSubmit={save} className="grid gap-6">
            <ErrorNote error={error ?? saveError} />
            <Card>
              <CardHeader><CardTitle>Practice</CardTitle></CardHeader>
              <CardContent className="grid gap-4 sm:grid-cols-3">
                <Field label="Name"><Input required value={p.name} onChange={(e) => set('name', e.target.value)} /></Field>
                <Field label="Type"><Input value={p.sector ?? ''} onChange={(e) => set('sector', e.target.value)} /></Field>
                <Field label="Staff"><Input type="number" min={0} value={p.staffCount} onChange={(e) => set('staffCount', Number(e.target.value))} /></Field>
              </CardContent>
            </Card>

            <Card>
              <CardHeader><CardTitle>Alerts</CardTitle><CardDescription>Where urgent problems are sent, besides this dashboard.</CardDescription></CardHeader>
              <CardContent className="grid gap-4 sm:grid-cols-2">
                <Field label="Alert email"><Input type="email" value={p.alertEmail ?? ''} onChange={(e) => set('alertEmail', e.target.value)} /></Field>
                <Field label="WhatsApp number" hint={p.whatsAppIncluded ? 'International format, for example +263 77 123 4567.' : 'WhatsApp alerts come with the Practice and Group plans.'}>
                  <Input value={p.alertWhatsApp ?? ''} disabled={!p.whatsAppIncluded} onChange={(e) => set('alertWhatsApp', e.target.value)} />
                </Field>
                <label className="flex items-center gap-3 text-sm"><Switch checked={p.emailAlerts} onCheckedChange={(v) => set('emailAlerts', v)} /> Email alerts</label>
                <label className="flex items-center gap-3 text-sm"><Switch checked={p.whatsAppAlerts} disabled={!p.whatsAppIncluded} onCheckedChange={(v) => set('whatsAppAlerts', v)} /> WhatsApp alerts</label>
                <div className="flex flex-wrap items-center gap-3 sm:col-span-2">
                  <Button type="button" variant="outline" disabled={testing} onClick={() => void sendTest()}><Send className="size-4" /> {testing ? 'Sending…' : 'Send test alert'}</Button>
                  <span className="text-xs text-muted-foreground">Save first. Sends a harmless test to the email and WhatsApp number above.</span>
                </div>
              </CardContent>
            </Card>

            <Card>
              <CardHeader>
                <CardTitle>Premises-only sign-in</CardTitle>
                <CardDescription>When on, people can only sign in and use the portal from the practice's own internet connection. Owners can always sign in, so you can't lock yourself out.</CardDescription>
              </CardHeader>
              <CardContent className="grid gap-4">
                <label className="flex items-center gap-3 text-sm"><Switch checked={p.restrictStaffToPremises} onCheckedChange={(v) => set('restrictStaffToPremises', v)} /> Staff only from the office</label>
                <label className="flex items-center gap-3 text-sm"><Switch checked={p.restrictApproversToPremises} onCheckedChange={(v) => set('restrictApproversToPremises', v)} /> IT approvers only from the office too (applies when staff are limited)</label>
                <Field label="Office network addresses" hint="Public IP addresses or ranges, separated by commas, for example 197.221.10.5 or 197.221.10.0/24.">
                  <Textarea rows={2} value={p.allowedNetworks} onChange={(e) => set('allowedNetworks', e.target.value)} />
                </Field>
                {p.yourAddress && (
                  <Button
                    type="button"
                    variant="outline"
                    size="sm"
                    className="w-fit"
                    onClick={() => set('allowedNetworks', [p.allowedNetworks, p.yourAddress].filter(Boolean).join(', '))}
                  >
                    <MapPin /> Add the address I'm using now ({p.yourAddress})
                  </Button>
                )}
              </CardContent>
            </Card>

            <Card>
              <CardHeader>
                <CardTitle>Suspicious repeat requests</CardTitle>
                <CardDescription>When one person raises the same kind of issue this many times within the window, the request is flagged and approvers get an instant alert.</CardDescription>
              </CardHeader>
              <CardContent className="grid gap-4 sm:grid-cols-2">
                <Field label="Requests"><Input type="number" min={2} max={50} value={p.repeatThreshold} onChange={(e) => set('repeatThreshold', Number(e.target.value))} /></Field>
                <Field label="Within (minutes)"><Input type="number" min={5} max={1440} value={p.repeatWindowMinutes} onChange={(e) => set('repeatWindowMinutes', Number(e.target.value))} /></Field>
              </CardContent>
            </Card>

            <Button type="submit" className="w-fit" disabled={busy}><Save /> {busy ? 'Saving…' : 'Save settings'}</Button>
          </form>
        ) : null)}

        <PasswordCard />

        {owner && (
          <Card className="border-destructive/30">
            <CardHeader><CardTitle>Your data</CardTitle><CardDescription>Download everything we hold for your practice, or delete it all.</CardDescription></CardHeader>
            <CardContent className="flex flex-wrap gap-3">
              <Button asChild variant="outline"><a href="/api/org/export"><Download /> Export all data</a></Button>
              <Button variant="destructive" onClick={() => setDeleting(true)}><Trash2 /> Delete practice</Button>
            </CardContent>
          </Card>
        )}
      </div>

      <Dialog open={deleting} onOpenChange={setDeleting}>
        <DialogContent>
          <DialogHeader>
            <DialogTitle>Delete {me?.organisation.name}?</DialogTitle>
            <DialogDescription>This removes every account, check, report and log for your practice. It can't be undone. Type the practice name to confirm.</DialogDescription>
          </DialogHeader>
          <Input value={confirmName} onChange={(e) => setConfirmName(e.target.value)} placeholder={me?.organisation.name} />
          <DialogFooter>
            <Button variant="outline" onClick={() => setDeleting(false)}>Keep it</Button>
            <Button variant="destructive" disabled={confirmName !== me?.organisation.name} onClick={deleteOrg}>Delete for good</Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>
    </>
  )
}
