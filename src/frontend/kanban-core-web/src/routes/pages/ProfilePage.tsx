import { useCallback, useEffect, useRef, useState, type FormEvent } from 'react'
import { ApiError } from '../../lib/api'
import {
  getMyProfile,
  updateMyProfile,
  type ProfileResponse,
  type UpdateProfileRequest,
} from '../../auth/authApi'
import { useAuth } from '../../auth/useAuth'
import { ErrorState, LoadingState } from '../../components/StateComponents'

const PROFILE_CONFLICT_REFRESH_TIMEOUT_MS = 10_000

type ProfileFormState = {
  email: string
  userName: string
  displayName: string
  phoneNumber: string
  concurrencyStamp: string
}

function toFormState(profile: ProfileResponse): ProfileFormState {
  return {
    email: profile.email ?? '',
    userName: profile.userName ?? '',
    displayName: profile.displayName ?? '',
    phoneNumber: profile.phoneNumber ?? '',
    concurrencyStamp: profile.concurrencyStamp ?? '',
  }
}

function extractValidationMessages(details: unknown) {
  if (!details || typeof details !== 'object' || !('errors' in details)) {
    return []
  }

  const errors = details.errors

  if (!errors || typeof errors !== 'object') {
    return []
  }

  return Object.values(errors)
    .flatMap(value => Array.isArray(value) ? value : [value])
    .filter((value): value is string => typeof value === 'string' && value.trim().length > 0)
}

function cleanProfileErrorMessage(message: string) {
  return message
    .trim()
    .replace(/^(?:the\s+)?parameter\s+['"`]?[^:'"`.-]+['"`]?\s*[:.-]\s*/i, '')
    .replace(/\s*\(\s*parameter\s+['"`][^'"`]+['"`]\s*\)\s*$/i, '')
    .trim()
}

function toReadableProfileError(
  error: unknown,
  fallback: string,
  options: { includeApiMessage?: boolean } = {},
) {
  const includeApiMessage = options.includeApiMessage ?? true

  if (error instanceof ApiError) {
    const validationMessages = extractValidationMessages(error.details)
    const validationMessage = validationMessages
      .map(cleanProfileErrorMessage)
      .find(message => message.length > 0)
    const apiMessage = cleanProfileErrorMessage(error.message)
    const statusText = error.statusText.trim()
    const hasUsefulApiMessage = Boolean(apiMessage) && apiMessage !== statusText

    return validationMessage ?? (includeApiMessage && hasUsefulApiMessage ? apiMessage : fallback)
  }

  return fallback
}

function hasProfileChanges(form: ProfileFormState, profile: ProfileResponse) {
  const currentProfileForm = toFormState(profile)

  return (
    form.email !== currentProfileForm.email ||
    form.userName !== currentProfileForm.userName ||
    form.displayName !== currentProfileForm.displayName ||
    form.phoneNumber !== currentProfileForm.phoneNumber
  )
}

function getProfileInitials(profile: ProfileResponse) {
  const nameParts = (profile.displayName || profile.userName || profile.email || '')
    .trim()
    .split(/\s+/)
    .filter(Boolean)

  if (nameParts.length >= 2) {
    return `${nameParts[0][0]}${nameParts[1][0]}`.toUpperCase()
  }

  const fallback = nameParts[0] ?? 'U'
  return fallback.slice(0, 2).toUpperCase()
}

function EditProfileIcon() {
  return (
    <svg
      className="project-side-action-icon"
      viewBox="0 0 24 24"
      aria-hidden="true"
      focusable="false"
    >
      <path d="M12 20h9" />
      <path d="M16.5 3.5a2.12 2.12 0 0 1 3 3L7 19l-4 1 1-4Z" />
    </svg>
  )
}

function isConcurrencyProfileError(error: unknown) {
  return error instanceof ApiError && error.status === 409
}

function isNoChangesProfileError(error: unknown) {
  return (
    error instanceof ApiError &&
    error.status === 400 &&
    error.message.trim().toLowerCase() === 'no changes detected.'
  )
}

function withTimeout<T>(operation: Promise<T>, timeoutMs: number): Promise<T> {
  return new Promise((resolve, reject) => {
    const timeout = window.setTimeout(() => {
      reject(new Error('Profile refresh timed out.'))
    }, timeoutMs)

    operation
      .then(resolve, reject)
      .finally(() => window.clearTimeout(timeout))
  })
}

export function ProfilePage() {
  const {
    isProfileLoading: isAuthProfileLoading,
    profile: authProfile,
    session,
    sessionGeneration,
    setProfile: setAuthProfile,
  } = useAuth()
  const [profile, setProfile] = useState<ProfileResponse | null>(authProfile)
  const [form, setForm] = useState<ProfileFormState | null>(null)
  const [loadError, setLoadError] = useState('')
  const [saveError, setSaveError] = useState('')
  const [successMessage, setSuccessMessage] = useState('')
  const [conflictMessage, setConflictMessage] = useState('')
  const [conflictRefreshError, setConflictRefreshError] = useState('')
  const [isEditModalOpen, setIsEditModalOpen] = useState(false)
  const [isConflictRefreshPending, setIsConflictRefreshPending] = useState(false)
  const [isProfileRequestPending, setIsProfileRequestPending] = useState(!authProfile)
  const [isSaving, setIsSaving] = useState(false)
  const profileRequestVersion = useRef(0)
  const hasSession = Boolean(session)
  const activeProfile = authProfile ?? profile
  const activeForm = form ?? (activeProfile ? toFormState(activeProfile) : null)
  const isLoading = !activeProfile && (isProfileRequestPending || isAuthProfileLoading)
  const isFormLocked = isSaving || Boolean(conflictMessage)
  const profileInitials = activeProfile ? getProfileInitials(activeProfile) : 'U'
  const updatedAtLabel = activeProfile?.updatedAt
    ? new Date(activeProfile.updatedAt).toLocaleString()
    : 'Unknown'

  const loadProfile = useCallback(async () => {
    const requestSessionGeneration = sessionGeneration

    if (!hasSession) {
      return false
    }

    const requestVersion = profileRequestVersion.current + 1
    profileRequestVersion.current = requestVersion
    setLoadError('')
    setIsProfileRequestPending(true)

    try {
      const currentProfile = await getMyProfile()

      if (profileRequestVersion.current !== requestVersion) {
        return false
      }

      const didApplyProfile = setAuthProfile(
        currentProfile,
        requestSessionGeneration,
      )

      if (!didApplyProfile) {
        return false
      }

      setProfile(currentProfile)
      setForm(toFormState(currentProfile))
      return true
    } catch (error) {
      if (profileRequestVersion.current === requestVersion) {
        setLoadError(
          toReadableProfileError(
            error,
            'Unable to load your profile. Please try again.',
            { includeApiMessage: false },
          ),
        )
      }

      return false
    } finally {
      if (profileRequestVersion.current === requestVersion) {
        setIsProfileRequestPending(false)
      }
    }
  }, [hasSession, sessionGeneration, setAuthProfile])

  useEffect(() => {
    if (authProfile) {
      return
    }

    if (isAuthProfileLoading) {
      return
    }

    const requestSessionGeneration = sessionGeneration

    if (!hasSession) {
      return
    }

    let isCurrent = true
    const requestVersion = profileRequestVersion.current + 1
    profileRequestVersion.current = requestVersion

    getMyProfile()
      .then((currentProfile) => {
        if (!isCurrent || profileRequestVersion.current !== requestVersion) {
          return
        }

        const didApplyProfile = setAuthProfile(
          currentProfile,
          requestSessionGeneration,
        )

        if (!didApplyProfile) {
          return
        }

        setProfile(currentProfile)
        setForm(toFormState(currentProfile))
      })
      .catch((error) => {
        if (!isCurrent || profileRequestVersion.current !== requestVersion) {
          return
        }

        setLoadError(
          toReadableProfileError(
            error,
            'Unable to load your profile. Please try again.',
            { includeApiMessage: false },
          ),
        )
      })
      .finally(() => {
        if (isCurrent && profileRequestVersion.current === requestVersion) {
          setIsProfileRequestPending(false)
        }
      })

    return () => {
      isCurrent = false
      if (profileRequestVersion.current === requestVersion) {
        profileRequestVersion.current += 1
      }
    }
  }, [authProfile, hasSession, isAuthProfileLoading, sessionGeneration, setAuthProfile])

  function updateField(field: keyof ProfileFormState, value: string) {
    setForm(currentForm => ({
      ...(currentForm ?? activeForm ?? {
        email: '',
        userName: '',
        displayName: '',
        phoneNumber: '',
        concurrencyStamp: '',
      }),
      [field]: value,
    }))
  }

  function openEditModal() {
    if (!activeProfile) {
      return
    }

    setForm(toFormState(activeProfile))
    setSaveError('')
    setSuccessMessage('')
    setIsEditModalOpen(true)
  }

  function closeEditModal() {
    if (isSaving) {
      return
    }

    if (activeProfile) {
      setForm(toFormState(activeProfile))
    }

    setSaveError('')
    setIsEditModalOpen(false)
  }

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()

    const requestSessionGeneration = sessionGeneration

    if (!activeForm || conflictMessage || !hasSession) {
      return
    }

    setSaveError('')
    setSuccessMessage('')
    setConflictMessage('')
    setConflictRefreshError('')

    if (activeProfile && !hasProfileChanges(activeForm, activeProfile)) {
      setSuccessMessage('No profile changes to save.')
      setIsEditModalOpen(false)
      return
    }

    setIsSaving(true)

    const request: UpdateProfileRequest = {
      email: activeForm.email,
      userName: activeForm.userName,
      displayName: activeForm.displayName,
      phoneNumber: activeForm.phoneNumber,
      concurrencyStamp: activeForm.concurrencyStamp,
    }

    try {
      await updateMyProfile(request)
      const refreshedProfile = await getMyProfile()
      const didApplyProfile = setAuthProfile(
        refreshedProfile,
        requestSessionGeneration,
      )

      if (!didApplyProfile) {
        return
      }

      setProfile(refreshedProfile)
      setForm(toFormState(refreshedProfile))
      setSuccessMessage('Profile updated.')
      setIsEditModalOpen(false)
    } catch (error) {
      if (isNoChangesProfileError(error)) {
        setSuccessMessage('No profile changes to save.')
        setIsEditModalOpen(false)
        return
      }

      if (isConcurrencyProfileError(error)) {
        setConflictMessage(toReadableProfileError(
          error,
          'Your profile was changed elsewhere. The latest profile will be loaded.',
          { includeApiMessage: false },
        ))
        return
      }

      setSaveError(
        toReadableProfileError(error, 'Unable to update your profile. Please try again.'),
      )
    } finally {
      setIsSaving(false)
    }
  }

  async function handleConflictAcknowledged() {
    setConflictRefreshError('')
    setIsConflictRefreshPending(true)

    const didReload = await withTimeout(
      loadProfile(),
      PROFILE_CONFLICT_REFRESH_TIMEOUT_MS,
    ).catch(() => {
      profileRequestVersion.current += 1
      setIsProfileRequestPending(false)
      return false
    })

    setIsConflictRefreshPending(false)

    if (didReload) {
      setConflictMessage('')
      setIsEditModalOpen(false)
      return
    }

    setConflictRefreshError('Unable to refresh profile data. Please try again.')
  }

  return (
    <div className={activeProfile ? 'profile-shell' : undefined}>
      <section
        className={activeProfile
          ? 'page-panel profile-panel has-fixed-action-rail'
          : 'page-panel profile-panel'}
        aria-labelledby="profile-title"
      >
      <div>
        <p className="eyebrow">Account settings</p>
        <h1 id="profile-title">Profile</h1>
        <p className="intro">
          Review and update the details attached to your KanbanCore account.
        </p>
      </div>

      {isLoading ? (
        <LoadingState
          title="Loading profile"
          message="Getting the latest account details for this workspace."
        />
      ) : null}

      {!activeProfile && !isLoading && loadError ? (
        <ErrorState
          title="Profile unavailable"
          message={loadError}
          onRetry={() => void loadProfile()}
        />
      ) : null}

      {!isLoading && activeProfile ? (
        <>
          <div className="profile-summary">
            <div className="profile-avatar" aria-hidden="true">
              {profileInitials}
            </div>
            <div className="profile-summary-main">
              <p className="profile-display-name">{activeProfile.displayName || 'No display name set'}</p>
              <p className="profile-identity">
                {activeProfile.userName ? `@${activeProfile.userName}` : 'Username not set'}
              </p>
            </div>
          </div>

          {saveError && !isEditModalOpen ? (
            <p className="form-error" role="alert">
              {saveError}
            </p>
          ) : null}

          {successMessage ? (
            <p className="form-success" role="status">
              {successMessage}
            </p>
          ) : null}

          <div className="profile-card">
            <div className="profile-card-header">
              <h2>Account Information</h2>
              <p>Core contact details for this workspace account.</p>
            </div>
            <dl className="profile-details">
              <div>
                <dt>Email</dt>
                <dd>{activeProfile.email || 'No email on file'}</dd>
              </div>
              <div>
                <dt>Username</dt>
                <dd>{activeProfile.userName || 'Not set'}</dd>
              </div>
              <div>
                <dt>Display Name</dt>
                <dd>{activeProfile.displayName || 'Not set'}</dd>
              </div>
              <div>
                <dt>Phone Number</dt>
                <dd>{activeProfile.phoneNumber || 'Not set'}</dd>
              </div>
            </dl>
          </div>

          <dl className="profile-metadata" aria-label="Profile metadata">
            <div>
              <dt>Last Updated</dt>
              <dd>{updatedAtLabel}</dd>
            </div>
          </dl>
        </>
      ) : null}

      {isEditModalOpen && activeForm ? (
        <div className="modal-backdrop" role="presentation">
          <div
            className="create-project-modal profile-edit-modal"
            role="dialog"
            aria-modal="true"
            aria-labelledby="profile-edit-title"
          >
            <div className="modal-header">
              <div>
                <p className="eyebrow">Account settings</p>
                <h2 id="profile-edit-title">Edit Profile</h2>
              </div>
            </div>

            <form className="login-form profile-form" onSubmit={handleSubmit}>
              {saveError ? (
                <p className="form-error" role="alert">
                  {saveError}
                </p>
              ) : null}

              {successMessage ? (
                <p className="form-success" role="status">
                  {successMessage}
                </p>
              ) : null}

              <div className="form-field">
                <label htmlFor="profile-email">Email</label>
                <input
                  id="profile-email"
                  type="email"
                  name="email"
                  autoComplete="email"
                  value={activeForm.email}
                  onChange={(event) => updateField('email', event.target.value)}
                  required
                />
              </div>

              <div className="form-field">
                <label htmlFor="profile-username">Username</label>
                <input
                  id="profile-username"
                  type="text"
                  name="userName"
                  autoComplete="username"
                  value={activeForm.userName}
                  onChange={(event) => updateField('userName', event.target.value)}
                  required
                />
              </div>

              <div className="form-field">
                <label htmlFor="profile-display-name">Display name</label>
                <input
                  id="profile-display-name"
                  type="text"
                  name="displayName"
                  autoComplete="name"
                  value={activeForm.displayName}
                  onChange={(event) => updateField('displayName', event.target.value)}
                  required
                />
              </div>

              <div className="form-field">
                <label htmlFor="profile-phone">Phone number</label>
                <input
                  id="profile-phone"
                  type="tel"
                  name="phoneNumber"
                  autoComplete="tel"
                  value={activeForm.phoneNumber}
                  onChange={(event) => updateField('phoneNumber', event.target.value)}
                  required
                />
              </div>

              <div className="modal-actions">
                <button
                  type="button"
                  className="secondary-button"
                  disabled={isSaving}
                  onClick={closeEditModal}
                >
                  Cancel
                </button>
                <button type="submit" disabled={isFormLocked}>
                  {isSaving ? 'Saving...' : 'Save profile'}
                </button>
              </div>
            </form>
          </div>
        </div>
      ) : null}

      {conflictMessage ? (
        <div className="modal-backdrop" role="presentation">
          <div
            className="profile-conflict-modal"
            role="alertdialog"
            aria-labelledby="profile-conflict-title"
            aria-describedby="profile-conflict-message"
          >
            <p className="eyebrow">Profile changed</p>
            <h2 id="profile-conflict-title">Refresh profile data</h2>
            <p id="profile-conflict-message">{conflictMessage}</p>
            {conflictRefreshError ? (
              <p className="profile-conflict-error" role="alert">
                {conflictRefreshError}
              </p>
            ) : null}
            <button
              type="button"
              disabled={isConflictRefreshPending}
              onClick={() => void handleConflictAcknowledged()}
            >
              {isConflictRefreshPending ? 'Refreshing...' : 'OK'}
            </button>
          </div>
        </div>
      ) : null}
      </section>

      {activeProfile ? (
        <nav className="project-side-actions profile-side-actions" aria-label="Profile actions">
          <button
            type="button"
            className="project-side-action"
            aria-label="Edit Profile"
            title="Edit Profile"
            onClick={openEditModal}
          >
            <EditProfileIcon />
          </button>
        </nav>
      ) : null}
    </div>
  )
}
