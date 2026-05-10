import { useAuth } from '../../auth/useAuth'

export function ProfilePage() {
  const { session, user } = useAuth()
  const displayName = user?.displayName || user?.userName || 'KanbanCore User'
  const email = user?.email || 'No email on file'
  const userName = user?.userName || 'Not set'

  return (
    <section className="page-panel profile-panel" aria-labelledby="profile-title">
      <div>
        <p className="eyebrow">Protected route</p>
        <h1 id="profile-title">Profile</h1>
        <p className="intro">
          Your session is active and this page is available only after sign in.
        </p>
      </div>

      <dl className="profile-details">
        <div>
          <dt>Name</dt>
          <dd>{displayName}</dd>
        </div>
        <div>
          <dt>Email</dt>
          <dd>{email}</dd>
        </div>
        <div>
          <dt>Username</dt>
          <dd>{userName}</dd>
        </div>
        <div>
          <dt>Token expires</dt>
          <dd>
            {session ? new Date(session.expiresAt).toLocaleString() : 'Unknown'}
          </dd>
        </div>
      </dl>
    </section>
  )
}
