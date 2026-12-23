import { useEffect, useMemo, useState } from 'react'
import { X } from 'lucide-react'
import { FormDialog } from '../../../../../../components/FormDialog.tsx'
import { AsyncSearchSelect } from '../../../../../../components/form/AsyncSearchSelect.tsx'
import { SelectField } from '../../../../../../components/form/SelectField.tsx'
import { TextareaWithCounter } from '../../../../../../components/form/TextareaWithCounter.tsx'
import { TextField } from '../../../../../../components/form/TextField.tsx'
import { ct, personDetail, personName, problemText, word } from '../communicationText.ts'
import { contactKey, isContact } from '../conversation.ts'
import type { CommunicationServices } from '../services/index.ts'
import { newIdempotencyKey } from '../services/shared.ts'
import { AUDIENCES, MESSAGE_MAX_LENGTH, SUBJECT_MAX_LENGTH, type Audience, type CreateThreadInput, type Person } from '../types.ts'

type NewThreadDialogProps = {
  requestId: number
  services: CommunicationServices
  /** The audience the filter shows, chosen first. */
  initialAudience: Audience
  canViewClinical: boolean
  /** B8: a closed request takes only Internal Team threads. */
  closed: boolean
  onCreate: (input: CreateThreadInput, key: string) => Promise<string | null>
  onClose: () => void
}

type Member = { userId: number; name: string; detail: string | null }

/**
 * New Thread: subject, audience, sensitivity (Clinical only for viewers with clinical access, and never lowered), the
 * team members to add (searched among people who may read it), the clinic contacts or crew member for a Clinic or
 * Crew thread, and the first message. An Approver thread adds the request's approvers itself.
 */
export function NewThreadDialog({ requestId, services, initialAudience, canViewClinical, closed, onCreate, onClose }: NewThreadDialogProps) {
  const audiences = closed ? (['InternalTeam'] as const) : AUDIENCES
  const [subject, setSubject] = useState('')
  const [audience, setAudience] = useState<Audience>(closed ? 'InternalTeam' : initialAudience)
  const [sensitivity, setSensitivity] = useState<'Standard' | 'Clinical'>('Standard')
  const [members, setMembers] = useState<Member[]>([])
  const [contacts, setContacts] = useState<Person[] | null>(null)
  const [contactsError, setContactsError] = useState<string | null>(null)
  // Every contact the audience offers is chosen unless unticked: all the clinic's, or the crew member.
  const [unticked, setUnticked] = useState<string[]>([])
  const [body, setBody] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [touched, setTouched] = useState(false)
  // One key for this dialog: a retry after no answer creates the thread once.
  const [key] = useState(newIdempotencyKey)

  useEffect(() => {
    const controller = new AbortController()
    services.people.contacts(requestId, controller.signal).then(
      (value) => setContacts(value),
      (problem) => {
        if (!controller.signal.aborted) setContactsError(problemText(problem))
      },
    )
    return () => controller.abort()
  }, [services, requestId])

  const contactKind = audience === 'Clinic' ? 'ClinicContact' : audience === 'Crew' ? 'CrewMember' : null
  const offered = useMemo(() => (contacts ?? []).filter((person) => person.kind === contactKind && person.contactId != null), [contacts, contactKind])
  const chosenContacts = offered.map(contactKey).filter((key) => !unticked.includes(key))

  const subjectError = touched && !subject.trim() ? ct('newThread.subjectRequired') : undefined
  const bodyError = touched && !body.trim() ? ct('newThread.bodyRequired') : undefined
  const contactError = touched && contactKind !== null && chosenContacts.length === 0 ? ct('newThread.contactRequired') : undefined

  const submit = async () => {
    setTouched(true)
    if (!subject.trim() || !body.trim() || (contactKind !== null && chosenContacts.length === 0)) {
      return
    }
    const chosen = offered.filter((person) => chosenContacts.includes(contactKey(person)))
    setBusy(true)
    setError(null)
    const problem = await onCreate(
      {
        subject: subject.trim(),
        audience,
        sensitivity,
        userIds: members.map((member) => member.userId),
        contacts: chosen.flatMap((person) =>
          person.contactId != null && isContact(person) ? [{ kind: person.kind as 'ClinicContact' | 'CrewMember', id: person.contactId }] : [],
        ),
        body,
      },
      key,
    )
    setBusy(false)
    if (problem) {
      setError(problem)
    } else {
      onClose()
    }
  }

  return (
    <FormDialog
      title={ct('newThread.title')}
      onSubmit={() => void submit()}
      onClose={onClose}
      submitLabel={ct('newThread.create')}
      cancelLabel={ct('newThread.cancel')}
      busy={busy}
      busyLabel={ct('newThread.creating')}
      error={error}
      size="wide"
    >
      <TextField label={ct('newThread.subject')} value={subject} onChange={setSubject} maxLength={SUBJECT_MAX_LENGTH} required error={subjectError} />
      <div className="comm-form-row">
        <SelectField
          label={ct('newThread.audience')}
          value={audience}
          onChange={(value) => {
            setAudience(value as Audience)
            setUnticked([])
          }}
          options={audiences.map((value) => ({ value, label: word('audiences', value) }))}
        />
        <SelectField
          label={ct('newThread.sensitivity')}
          value={sensitivity}
          onChange={(value) => setSensitivity(value === 'Clinical' ? 'Clinical' : 'Standard')}
          options={[
            { value: 'Standard', label: word('sensitivity', 'Standard') },
            ...(canViewClinical ? [{ value: 'Clinical', label: word('sensitivity', 'Clinical') }] : []),
          ]}
          hint={canViewClinical ? ct('newThread.sensitivityHint') : undefined}
        />
      </div>

      {contactKind !== null ? (
        <fieldset className="comm-fieldset">
          <legend>{contactKind === 'ClinicContact' ? ct('newThread.contacts') : ct('newThread.crew')}</legend>
          {contactsError ? <p className="comm-error">{contactsError}</p> : null}
          {contacts !== null && offered.length === 0 ? <p className="comm-hint">{ct('newThread.noContacts')}</p> : null}
          {offered.map((person) => (
            <label key={contactKey(person)} className="comm-check">
              <input
                type="checkbox"
                checked={chosenContacts.includes(contactKey(person))}
                onChange={(event) =>
                  setUnticked((list) => (event.target.checked ? list.filter((item) => item !== contactKey(person)) : [...list, contactKey(person)]))
                }
              />
              {personName(person)}
              {personDetail(person) ? <span className="comm-muted"> · {personDetail(person)}</span> : null}
            </label>
          ))}
          {contactError ? (
            <p className="comm-error" role="alert">
              {contactError}
            </p>
          ) : null}
        </fieldset>
      ) : null}

      <div className="comm-fieldset">
        <AsyncSearchSelect<Member>
          label={ct('newThread.teamMembers')}
          hint={ct('newThread.teamHint')}
          placeholder={ct('newThread.searchPeople')}
          value={null}
          onChange={(member) => {
            if (member && !members.some((item) => item.userId === member.userId)) {
              setMembers((list) => [...list, member])
            }
          }}
          search={async (text, _page, signal) => {
            const people = await services.people.mentionable(requestId, text, { sensitivity }, signal)
            const items = people.flatMap((person) => (person.userId != null ? [{ userId: person.userId, name: personName(person), detail: person.detail ?? null }] : []))
            return { items, hasMore: false }
          }}
          getKey={(member) => member.userId}
          getLabel={(member) => member.name}
          renderOption={(member) => (
            <span>
              {member.name}
              {member.detail ? <span className="comm-muted"> · {member.detail}</span> : null}
            </span>
          )}
        />
        {members.length > 0 ? (
          <ul className="comm-people">
            {members.map((member) => (
              <li key={member.userId} className="comm-chip">
                {member.name}
                <button
                  type="button"
                  className="comm-icon-button"
                  aria-label={ct('newThread.removePerson', { name: member.name })}
                  onClick={() => setMembers((list) => list.filter((item) => item.userId !== member.userId))}
                >
                  <X size={14} aria-hidden="true" />
                </button>
              </li>
            ))}
          </ul>
        ) : null}
      </div>

      <TextareaWithCounter label={ct('newThread.firstMessage')} value={body} onChange={setBody} maxLength={MESSAGE_MAX_LENGTH} rows={4} required error={bodyError} />
    </FormDialog>
  )
}
