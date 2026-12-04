import { useSession } from '../auth/sessionContext.ts'

type NoAccessPageProps = {
  title: string
  /** False when the user's roles allow no page at all (e.g. no role assigned yet). */
  hasAnyPage: boolean
}

/** Shown instead of a page the user's roles do not allow. */
export function NoAccessPage({ title, hasAnyPage }: NoAccessPageProps) {
  const { user } = useSession()
  const roles = user.roles.length > 0 ? user.roles.join(', ') : 'no role'

  return (
    <div className="coming-soon">
      <h1 className="page-header__title">{hasAnyPage ? title : 'No access yet'}</h1>
      <p className="page-header__subtitle">
        {hasAnyPage
          ? `Your role (${roles}) does not include this page.`
          : `Your account has ${user.roles.length > 0 ? `the role ${roles}, which opens no pages` : 'no role yet'}.`}{' '}
        If you need access, ask your ImmunoCare administrator.
      </p>
    </div>
  )
}
