import { useState, type FormEvent } from 'react'
import { useNavigate } from 'react-router-dom'
import { ApiError } from '../lib/api'
import { createProject } from '../projects/projectsApi'

type CreateProjectErrors = {
  name?: string
  description?: string
  form?: string
}

type CreateProjectModalProps = {
  onClose: () => void
}

function getValidationErrors(name: string, description: string): CreateProjectErrors {
  const errors: CreateProjectErrors = {}

  if (!name.trim()) {
    errors.name = 'Project name is required.'
  }

  if (!description.trim()) {
    errors.description = 'Project description is required.'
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
  const [name, setName] = useState('')
  const [description, setDescription] = useState('')
  const [errors, setErrors] = useState<CreateProjectErrors>({})
  const [isSubmitting, setIsSubmitting] = useState(false)
  const [isDiscardPromptOpen, setIsDiscardPromptOpen] = useState(false)
  const hasDraftInput = Boolean(name.trim() || description.trim())

  function handleCloseRequested() {
    if (hasDraftInput) {
      setIsDiscardPromptOpen(true)
      return
    }

    onClose()
  }

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()

    const validationErrors = getValidationErrors(name, description)

    if (Object.keys(validationErrors).length > 0) {
      setErrors(validationErrors)
      return
    }

    setErrors({})
    setIsSubmitting(true)

    try {
      const project = await createProject({
        name: name.trim(),
        description: description.trim(),
      })

      navigate(`/projects/${project.id}`, { replace: true })
    } catch (error) {
      setErrors({ form: toReadableCreateProjectError(error) })
    } finally {
      setIsSubmitting(false)
    }
  }

  return (
    <div className="modal-backdrop" role="presentation">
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
          <button
            type="button"
            className="modal-close-button"
            aria-label="Close create project"
            onClick={handleCloseRequested}
          >
            <span aria-hidden="true">x</span>
          </button>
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
            <textarea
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

          <div className="form-actions">
            <button type="submit" disabled={isSubmitting}>
              {isSubmitting ? 'Creating project...' : 'Create project'}
            </button>
            <button type="button" className="secondary-button" onClick={onClose}>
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
            The project name or description has not been saved yet.
          </p>
          <div className="modal-actions">
            <button type="button" className="primary-action-button" onClick={onClose}>
              Discard
            </button>
            <button
              type="button"
              className="secondary-button"
              onClick={() => setIsDiscardPromptOpen(false)}
            >
              Keep editing
            </button>
          </div>
        </section>
      ) : null}
    </div>
  )
}
