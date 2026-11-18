import { MarkdownEditor } from './MarkdownEditor'
import { useEffect, useRef, useState, type FormEvent } from 'react'
import { useNavigate } from 'react-router-dom'
import { getDateInputFormatError, toUtcIsoDate } from '../boards/boardForms'
import { ApiError } from '../lib/api'
import { useRequestMutation } from '../lib/requestState'
import { createProject } from '../projects/projectsApi'

type CreateProjectErrors = {
  name?: string
  description?: string
  startDate?: string
  endDate?: string
  form?: string
}

type CreateProjectModalProps = {
  onClose: () => void
}

function getValidationErrors(
  name: string,
  description: string,
  startDate: string,
  endDate: string,
): CreateProjectErrors {
  const errors: CreateProjectErrors = {}

  if (!name.trim()) {
    errors.name = 'Project name is required.'
  }

  if (!description.trim()) {
    errors.description = 'Project description is required.'
  }

  const startDateFormatError = getDateInputFormatError('Start date', startDate)
  const endDateFormatError = getDateInputFormatError('End date', endDate)

  if (startDateFormatError) {
    errors.startDate = startDateFormatError
  }

  if (endDateFormatError) {
    errors.endDate = endDateFormatError
  }

  if (!errors.startDate && !errors.endDate && !startDate && endDate) {
    errors.startDate = 'Start date is required when an end date is set.'
  }

  if (!errors.startDate && !errors.endDate && startDate && endDate && endDate < startDate) {
    errors.endDate = 'End date cannot be earlier than start date.'
  }

  return errors
}

function toReadableCreateProjectError(error: unknown) {
  if (error instanceof ApiError) {
    if (error.status === 409) {
      return error.message || 'A project with that name already exists.'
    }

    return error.message || 'Unable to create project. Please try again.'
  }

  return 'Unable to reach KanbanCore. Please try again.'
}

export function CreateProjectModal({ onClose }: CreateProjectModalProps) {
  const navigate = useNavigate()
  const modalRef = useRef<HTMLDivElement>(null)
  const [name, setName] = useState('')
  const [description, setDescription] = useState('')
  const [startDate, setStartDate] = useState('')
  const [endDate, setEndDate] = useState('')
  const [errors, setErrors] = useState<CreateProjectErrors>({})
  const [isDiscardPromptOpen, setIsDiscardPromptOpen] = useState(false)
  const createProjectMutation = useRequestMutation({
    getErrorMessage: toReadableCreateProjectError,
    mutate: createProject,
  })
  const isSubmitting = createProjectMutation.isPending
  const hasDraftInput = Boolean(name.trim() || description.trim() || startDate || endDate)

  useEffect(() => {
    const previousFocus = document.activeElement instanceof HTMLElement ? document.activeElement : null
    const dialog = modalRef.current?.querySelector<HTMLElement>(isDiscardPromptOpen ? '[role="alertdialog"]' : '[role="dialog"]')
    const getControls = () => Array.from(dialog?.querySelectorAll<HTMLElement>(
      'a[href], button:not([disabled]), input:not([disabled]), textarea:not([disabled]), select:not([disabled]), [tabindex="0"]',
    ) ?? [])
    getControls()[0]?.focus()

    function keepFocusInDialog(event: KeyboardEvent) {
      if (event.key !== 'Tab') return
      const controls = getControls()
      const first = controls[0]
      const last = controls[controls.length - 1]
      if (event.shiftKey && document.activeElement === first) {
        event.preventDefault()
        last?.focus()
      } else if (!event.shiftKey && document.activeElement === last) {
        event.preventDefault()
        first?.focus()
      }
    }

    document.addEventListener('keydown', keepFocusInDialog)
    return () => {
      document.removeEventListener('keydown', keepFocusInDialog)
      if (previousFocus && document.contains(previousFocus)) previousFocus.focus()
    }
  }, [isDiscardPromptOpen])

  function handleCloseRequested() {
    if (isSubmitting) {
      return
    }

    if (hasDraftInput) {
      setIsDiscardPromptOpen(true)
      return
    }

    onClose()
  }

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()

    const validationErrors = getValidationErrors(name, description, startDate, endDate)

    if (Object.keys(validationErrors).length > 0) {
      setErrors(validationErrors)
      return
    }

    setErrors({})

    try {
      const project = await createProjectMutation.run({
        name: name.trim(),
        description: description.trim(),
        startDate: toUtcIsoDate(startDate),
        endDate: toUtcIsoDate(endDate),
      })

      navigate(`/projects/${project.id}`, { replace: true })
    } catch (error) {
      setErrors({ form: toReadableCreateProjectError(error) })
    }
  }

  return (
    <div ref={modalRef} className="modal-backdrop" role="presentation">
      <section
        className="create-project-modal"
        role="dialog"
        aria-modal="true"
        aria-labelledby="create-project-title"
      >
        <div className="modal-header">
          <div>
            <p className="eyebrow">Workspace projects</p>
            <h2 id="create-project-title">Create project</h2>
          </div>
        </div>

        <form className="login-form project-form" noValidate onSubmit={handleSubmit}>
          {errors.form ? (
            <p className="form-error" role="alert">
              {errors.form}
            </p>
          ) : null}

          <div className="form-field">
            <label htmlFor="project-name">Project name</label>
            <input
              id="project-name"
              type="text"
              name="name"
              value={name}
              aria-invalid={Boolean(errors.name)}
              aria-describedby={errors.name ? 'project-name-error' : undefined}
              onChange={(event) => {
                setName(event.target.value)
                setErrors(currentErrors => ({ ...currentErrors, name: undefined }))
              }}
            />
            {errors.name ? (
              <p id="project-name-error" className="field-error">
                {errors.name}
              </p>
            ) : null}
          </div>

          <div className="form-field">
            <label htmlFor="project-description">Project description</label>
            <MarkdownEditor
              id="project-description"
              name="description"
              value={description}
              aria-invalid={Boolean(errors.description)}
              aria-describedby={
                errors.description ? 'project-description-error' : undefined
              }
              onChange={(event) => {
                setDescription(event.target.value)
                setErrors(currentErrors => ({
                  ...currentErrors,
                  description: undefined,
                }))
              }}
            />
            {errors.description ? (
              <p id="project-description-error" className="field-error">
                {errors.description}
              </p>
            ) : null}
          </div>

          <div className="project-date-fields">
            <div className="form-field project-date-field">
              <label htmlFor="project-start-date">Start date</label>
              <input
                id="project-start-date"
                type="date"
                name="startDate"
                value={startDate}
                aria-invalid={Boolean(errors.startDate)}
                aria-describedby={
                  errors.startDate ? 'project-start-date-error' : undefined
                }
                onChange={(event) => {
                  setStartDate(event.target.value)
                  setErrors(currentErrors => ({
                    ...currentErrors,
                    startDate: undefined,
                    endDate: undefined,
                  }))
                }}
              />
              <p
                id="project-start-date-error"
                className="field-error project-date-error"
              >
                {errors.startDate}
              </p>
            </div>

            <div className="form-field project-date-field">
              <label htmlFor="project-end-date">End date</label>
              <input
                id="project-end-date"
                type="date"
                name="endDate"
                value={endDate}
                aria-invalid={Boolean(errors.endDate)}
                aria-describedby={
                  errors.endDate ? 'project-end-date-error' : undefined
                }
                onChange={(event) => {
                  setEndDate(event.target.value)
                  setErrors(currentErrors => ({
                    ...currentErrors,
                    startDate: undefined,
                    endDate: undefined,
                  }))
                }}
              />
              <p
                id="project-end-date-error"
                className="field-error project-date-error"
              >
                {errors.endDate}
              </p>
            </div>
          </div>

          <div className="form-actions">
            <button type="submit" disabled={isSubmitting}>
              {isSubmitting ? 'Creating project...' : 'Create project'}
            </button>
            <button
              type="button"
              className="cancel-button"
              disabled={isSubmitting}
              onClick={handleCloseRequested}
            >
              Cancel
            </button>
          </div>
        </form>
      </section>

      {isDiscardPromptOpen ? (
        <section
          className="discard-project-modal"
          role="alertdialog"
          aria-modal="true"
          aria-labelledby="discard-project-title"
          aria-describedby="discard-project-message"
        >
          <p className="eyebrow">Unsaved project</p>
          <h2 id="discard-project-title">Discard changes?</h2>
          <p id="discard-project-message">
            The project details have not been saved yet.
          </p>
          <div className="modal-actions">
            <button
              type="button"
              className="primary-action-button"
              disabled={isSubmitting}
              onClick={() => setIsDiscardPromptOpen(false)}
            >
              Keep editing
            </button>
            <button
              type="button"
              className="danger-button"
              disabled={isSubmitting}
              onClick={onClose}
            >
              Discard
            </button>
          </div>
        </section>
      ) : null}
    </div>
  )
}
