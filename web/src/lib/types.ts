export type Role = 'Member' | 'ItApprover' | 'Owner'

export interface Me {
  id: string
  name: string
  email: string
  role: Role
  isApprover: boolean
  isPlatformAdmin: boolean
  organisation: { id: string; name: string; plan: string; status: string; trialEndsAt: string; isDemo: boolean }
  ai: { enabled: boolean; model?: string | null }
}

export interface Alert { id: string; severity: 'Info' | 'Warning' | 'Critical'; title: string; detail?: string; createdAt: string; resolvedAt?: string; resolvedBy?: string }
export interface Site { id: string; domain: string; frequency: string; lastGrade?: string; lastScore?: number; lastScanAt?: string; nextScanAt?: string }
export interface Office {
  id: string; name: string; tokenHint: string; lastSeenAt?: string; lastVerdict?: string; hostname?: string; os?: string; agentVersion?: string
  lastPublicIp?: string; online: boolean; supportedFixes: string[]; suggestedFixes: string[]; lastSummary?: string; lastCheckId?: string; expectedDownMbps?: number
}
export interface FixDef { id: string; title: string; problem: string; whatItDoes: string; risk: string; requiresElevation: boolean; reversible: boolean; needsApproval: boolean; rebootRequired: boolean }
export interface FixJob {
  id: string; officeId: string; officeName?: string; fixId: string; title: string; status: string; requestedByName: string; reason?: string
  decidedByName?: string; createdAt: string; expiresAt: string; completedAt?: string; resultMessage?: string; canUndo: boolean
}
export interface HelpReq {
  id: string; userName: string; topic: string; topicName: string; message: string; autoReply: string; suggestedFixes: string[]
  status: 'Open' | 'Answered' | 'Closed'; suspicious: boolean; aiAnswered: boolean; response?: string; respondedByName?: string; createdAt: string; officeId?: string
}
export interface AuditEntry { id: number; actor: string; action: string; detail: string; ip?: string; createdAt: string }
export interface ChecklistItem { id: string; question: string; weight: number; why: string; fix: string }
