import { ClipboardList, FileBadge, HeartPulse, Lightbulb, Paperclip, Scale, ShieldCheck, Syringe, User, type LucideIcon } from 'lucide-react'
import type { SummarySection } from './types.ts'

export const SECTION_ICONS: Record<SummarySection, LucideIcon> = {
  'personal-info': User,
  'medical-history': ClipboardList,
  certificates: FileBadge,
  examinations: HeartPulse,
  'fit-to-work': ShieldCheck,
  immunizations: Syringe,
  attachments: Paperclip,
  'compliance-notes': Scale,
  insights: Lightbulb,
}
