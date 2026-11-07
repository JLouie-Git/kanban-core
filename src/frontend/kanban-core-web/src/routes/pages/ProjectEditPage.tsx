import { MarkdownEditor } from '../../components/MarkdownEditor'
import { useCallback, useEffect, useRef, useState, type FormEvent } from 'react'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { formatDateInputValue, getDateInputFormatError, toUtcIsoDate } from '../../boards/boardForms'
import { ErrorState, LoadingState } from '../../components/StateComponents'
import { ApiError } from '../../lib/api'
import {
  getProjectDetails,
  updateProject,
  type ProjectDetails,
} from '../../projects/projectsApi'

type ProjectFormState = {
  name: string
  description: string
  startDate: string
  endDate: string
  version: number
}

type ProjectFormErrors = {
  name?: string
  description?: string
  startDate?: string
  endDate?: string
  form?: string
}

function toFormState(project: ProjectDetails): ProjectFormState {
  return {
    name: project.name,
    description: project.description ?? '',
    startDate: formatDateInputValue(project.startDate),
    endDate: formatDateInputValue(project.endDate),
    version: project.version,
  }
}

function getValidationErrors(form: ProjectFormState): ProjectFormErrors {
  const errors: ProjectFormErrors = {}

  if (!form.name.trim()) {
    errors.name = 'Project name is required.'
  }

  if (!form.description.trim()) {
    errors.description = 'Project description is required.'
  }

  const startDateFormatError = getDateInputFormatError('Start date', form.startDate)
  const endDateFormatError = getDateInputFormatError('End date', form.endDate)

  if (startDateFormatError) {
    errors.startDate = startDateFormatError
  }

  if (endDateFormatError) {
    errors.endDate = endDateFormatError
  }

  if (!errors.startDate && !errors.endDate && !form.startDate && form.endDate) {
    errors.startDate = 'Start date is required when an end date is set.'
  }

  if (!errors.startDate && !errors.endDate && form.startDate && form.endDate && form.endDate < form.startDate) {
    errors.endDate = 'End date cannot be earlier than start date.'
  }

  return errors
}

function hasProjectChanges(form: ProjectFormState, project: ProjectDetails) {
  const currentForm = toFormState(project)

  return (
    form.name.trim() !== currentForm.name ||
    form.description.trim() !== currentForm.description ||
    form.startDate !== currentForm.startDate ||
    form.endDate !== currentForm.endDate
  )
}

function toReadableProjectEditError(error: unknown, fallback: string) {
  if (error instanceof ApiError) {
    return error.message || fallback
  }

  return 'Unable to reach KanbanCore. Please try again.'
}

function isConcurrencyProjectError(error: unknown) {
  return (
    error instanceof ApiError &&
    error.status === 409 &&
    error.message.trim().toLowerCase().includes('modified')
  )
}

function isNoChangesProjectError(error: unknown) {
  return (
    error instanceof ApiError &&
    error.status === 400 &&
    error.message.trim().toLowerCase() === 'no changes detected.'
  )
}

export function ProjectEditPage() {
  const { projectId } = useParams()
  const navigate = useNavigate()
  const [project, setProject] = useState<ProjectDetails | null>(null)
  const [form, setForm] = useState<ProjectFormState | null>(null)
  const [loadError, setLoadError] = useState('')
  const [errors, setErrors] = useState<ProjectFormErrors>({})
  const [successMessage, setSuccessMessage] = useState('')
  const [conflictMessage, setConflictMessage] = useState('')
  const [requiresRefreshAfterSave, setRequiresRefreshAfterSave] = useState(false)
  const [isLoading, setIsLoading] = useState(Boolean(projectId))
  const [isSaving, setIsSaving] = useState(false)
  const [isRefreshingConflict, setIsRefreshingConflict] = useState(false)
  const requestVersion = useRef(0)

  const loadProject = useCallback(async () => {
    if (!projectId) {
      setProject(null)
      setForm(null)
      setLoadError('Project id is missing.')
      setIsLoading(false)
      return false
    }

    const currentRequestVersion = requestVersion.current + 1
    requestVersion.current = currentRequestVersion
    setIsLoading(true)
    setLoadError('')

    try {
      const nextProject = await getProjectDetails(projectId)

      if (requestVersion.current !== currentRequestVersion) {
        return false
      }

      setProject(nextProject)
      setForm(toFormState(nextProject))
      setRequiresRefreshAfterSave(false)
      return true
    } catch (error) {
      if (requestVersion.current === currentRequestVersion) {
        setProject(null)
        setForm(null)
        setLoadError(toReadableProjectEditError(
          error,
          'Unable to load this project. Please try again.',
        ))
      }

      return false
    } finally {
      if (requestVersion.current === currentRequestVersion) {
        setIsLoading(false)
      }
    }
  }, [projectId])

  useEffect(() => {
    let isCurrent = true

    async function loadProjectAfterEffect() {
      await Promise.resolve()

      if (isCurrent) {
        await loadProject()
      }
    }

    void loadProjectAfterEffect()

    return () => {
      isCurrent = false
      requestVersion.current += 1
    }
  }, [loadProject])

  function updateField(field: keyof ProjectFormState, value: string) {
    setForm(currentForm => currentForm ? { ...currentForm, [field]: value } : currentForm)
    setErrors(currentErrors => ({ ...currentErrors, [field]: undefined, form: undefined }))
    setSuccessMessage('')
  }

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()

    if (
      !projectId ||
      !project ||
      !form ||
      !project.isOwner ||
      !project.isActive ||
      isSaving ||
      conflictMessage ||
      requiresRefreshAfterSave
    ) {
      return
    }

    const validationErrors = getValidationErrors(form)

    if (Object.keys(validationErrors).length > 0) {
      setErrors(validationErrors)
      return
    }

    if (!hasProjectChanges(form, project)) {
      setSuccessMessage('No project changes to save.')
      return
    }

    setErrors({})
    setSuccessMessage('')
    setConflictMessage('')
    setIsSaving(true)

    try {
      await updateProject(projectId, {
        name: form.name.trim(),
        description: form.description.trim(),
        startDate: toUtcIsoDate(form.startDate),
        endDate: toUtcIsoDate(form.endDate),
        version: form.version,
      })
    } catch (error) {
      if (isNoChangesProjectError(error)) {
        setSuccessMessage('No project changes to save.')
        setIsSaving(false)
        return
      }

      if (isConcurrencyProjectError(error)) {
        setConflictMessage(toReadableProjectEditError(
          error,
          'This project was changed elsewhere. Refresh the latest project data before saving again.',
        ))
        setIsSaving(false)
        return
      }

      setErrors({
        form: toReadableProjectEditError(
          error,
          'Unable to update this project. Please try again.',
        ),
      })
      setIsSaving(false)
      return
    }

    try {
      const refreshedProject = await getProjectDetails(projectId)
      setProject(refreshedProject)
      setForm(toFormState(refreshedProject))
      navigate(`/projects/${projectId}`, {
        replace: true,
        state: { toastMessage: 'Project updated.' },
      })
    } catch (error) {
      setSuccessMessage('Project updated. The latest details could not be refreshed yet.')
      setRequiresRefreshAfterSave(true)
      setErrors({
        form: toReadableProjectEditError(
          error,
          'Unable to refresh the latest project details. Please try again.',
        ),
      })
    } finally {
      setIsSaving(false)
    }
  }

  async function handleConflictRefresh() {
    setIsRefreshingConflict(true)
    const didReload = await loadProject()
    setIsRefreshingConflict(false)

    if (didReload) {
      setConflictMessage('')
    }
  }

  async function handleSavedProjectRefresh() {
    setErrors({})
    await loadProject()
  }

  const isUnauthorized = Boolean(project && !project.isOwner)
  const isInactive = Boolean(project?.isOwner && !project.isActive)
  const isFormLocked = isSaving || Boolean(conflictMessage) || requiresRefreshAfterSave

  return (
    <section className="page-panel projects-panel" aria-labelledby="project-edit-title">
      <div>
        <p className="eyebrow">Project settings</p>
        <h1 id="project-edit-title">Edit project</h1>
        <p className="intro">Update the editable details for this project.</p>
      </div>

      {isLoading ? (
        <LoadingState title="Loading project" message="Getting the latest project details." />
      ) : null}

      {!isLoading && loadError ? (
        <ErrorState
          title="Project unavailable"
          message={loadError}
          onRetry={() => void loadProject()}
          action={(
            <Link className="button-link" to="/projects">
              Go back
            </Link>
          )}
        />
      ) : null}

      {!isLoading && isUnauthorized ? (
        <ErrorState
          title="Edit unavailable"
          message="Only the project owner can update project information."
          action={(
            <Link className="button-link" to={`/projects/${projectId}`}>
              Back to project
            </Link>
          )}
        />
      ) : null}

      {!isLoading && isInactive ? (
        <ErrorState
          title="Edit unavailable"
          message="Inactive projects cannot be edited."
          action={(
            <Link className="button-link" to={`/projects/${projectId}`}>
              Back to project
            </Link>
          )}
        />
      ) : null}

      {!isLoading && !loadError && project?.isOwner && project.isActive && form ? (
        <form className="login-form project-form" noValidate onSubmit={handleSubmit}>
          {errors.form ? (
            <p className="form-error" role="alert">
              {errors.form}
            </p>
          ) : null}

          {successMessage ? (
            <p className="form-success" role="status">
              {successMessage}
            </p>
          ) : null}

          {requiresRefreshAfterSave ? (
            <div className="state-actions">
              <button type="button" onClick={() => void handleSavedProjectRefresh()}>
                Refresh project data
              </button>
            </div>
          ) : null}

          <div className="form-field">
            <label htmlFor="project-edit-name">Project name</label>
            <input
              id="project-edit-name"
              type="text"
              value={form.name}
              aria-invalid={Boolean(errors.name)}
              aria-describedby={errors.name ? 'project-edit-name-error' : undefined}
              disabled={isFormLocked}
              onChange={(event) => updateField('name', event.target.value)}
            />
            {errors.name ? (
              <p id="project-edit-name-error" className="field-error">
                {errors.name}
              </p>
            ) : null}
          </div>

          <div className="form-field">
            <label htmlFor="project-edit-description">Project description</label>
            <MarkdownEditor
              id="project-edit-description"
              value={form.description}
              aria-invalid={Boolean(errors.description)}
              aria-describedby={
                errors.description ? 'project-edit-description-error' : undefined
              }
              disabled={isFormLocked}
              onChange={(event) => updateField('description', event.target.value)}
            />
            {errors.description ? (
              <p id="project-edit-description-error" className="field-error">
                {errors.description}
              </p>
            ) : null}
          </div>

          <div className="project-date-fields">
            <div className="form-field project-date-field">
              <label htmlFor="project-edit-start-date">Start date</label>
              <input
                id="project-edit-start-date"
                type="date"
                value={form.startDate}
                aria-invalid={Boolean(errors.startDate)}
                aria-describedby={
                  errors.startDate ? 'project-edit-start-date-error' : undefined
                }
                disabled={isFormLocked}
                onChange={(event) => updateField('startDate', event.target.value)}
              />
              <p id="project-edit-start-date-error" className="field-error project-date-error">
                {errors.startDate}
              </p>
            </div>

            <div className="form-field project-date-field">
              <label htmlFor="project-edit-end-date">End date</label>
              <input
                id="project-edit-end-date"
                type="date"
                value={form.endDate}
                aria-invalid={Boolean(errors.endDate)}
                aria-describedby={
                  errors.endDate ? 'project-edit-end-date-error' : undefined
                }
                disabled={isFormLocked}
                onChange={(event) => updateField('endDate', event.target.value)}
              />
              <p id="project-edit-end-date-error" className="field-error project-date-error">
                {errors.endDate}
              </p>
            </div>
          </div>

          <div className="form-actions">
            <button type="submit" disabled={isFormLocked}>
              {isSaving ? 'Saving project...' : 'Save project'}
            </button>
            <Link className="button-link cancel-button" to={`/projects/${projectId}`}>
              Cancel
            </Link>
          </div>
        </form>
      ) : null}

      {conflictMessage ? (
        <div className="modal-backdrop" role="presentation">
          <div
            className="profile-conflict-modal"
            role="alertdialog"
            aria-labelledby="project-conflict-title"
            aria-describedby="project-conflict-message"
          >
            <p className="eyebrow">Project changed</p>
            <h2 id="project-conflict-title">Refresh project data</h2>
            <p id="project-conflict-message">{conflictMessage}</p>
            <button
              type="button"
              disabled={isRefreshingConflict}
              onClick={() => void handleConflictRefresh()}
            >
              {isRefreshingConflict ? 'Refreshing...' : 'OK'}
            </button>
          </div>
        </div>
      ) : null}
    </section>
  )
}
