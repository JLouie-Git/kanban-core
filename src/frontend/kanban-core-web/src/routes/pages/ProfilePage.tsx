export function ProfilePage() {
  return (
    <section className="page-panel profile-panel" aria-labelledby="profile-title">
      <div>
        <p className="eyebrow">Protected route</p>
        <h1 id="profile-title">Profile</h1>
        <p className="intro">
          This authenticated page is rendered inside the shared workspace layout.
        </p>
      </div>

      <dl className="profile-details">
        <div>
          <dt>Name</dt>
          <dd>KanbanCore User</dd>
        </div>
        <div>
          <dt>Role</dt>
          <dd>Workspace member</dd>
        </div>
        <div>
          <dt>Status</dt>
          <dd>Layout ready</dd>
        </div>
      </dl>
    </section>
  )
}
