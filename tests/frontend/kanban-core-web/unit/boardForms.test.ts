import { describe, expect, it } from 'vitest'
import { ApiError } from '@app/lib/api'
import {
  BOARD_COLUMN_NAME_MAX_LENGTH,
  canCreateBoardTasks,
  canManageBoardResources,
  getBoardFormValidationErrors,
  getBoardResourceNameError,
  getBoardScheduleFormPayload,
  getDateInputFormatError,
  isValidDateInputValue,
  toReadableBoardResourceMutationError,
} from '@app/boards/boardForms'

describe('board form utilities', () => {
  it('validates shared board schedule form rules', () => {
    expect(getBoardFormValidationErrors('', '', '', '2026-07-01')).toEqual({
      name: 'Board name is required.',
      startDate: 'Start date is required when an end date is set.',
    })

    expect(getBoardFormValidationErrors(
      'Launch board',
      '',
      '2026-07-02',
      '2026-07-01',
    )).toEqual({
      endDate: 'End date cannot be earlier than start date.',
    })

    expect(getBoardFormValidationErrors(
      'Launch board',
      '',
      '2026-02-31',
      '2026-07-01',
    )).toEqual({
      startDate: 'Start date must be a valid date.',
    })
  })

  it('validates date input format before date payload conversion', () => {
    expect(isValidDateInputValue('')).toBe(true)
    expect(isValidDateInputValue('2026-07-01')).toBe(true)
    expect(isValidDateInputValue('07/01/2026')).toBe(false)
    expect(isValidDateInputValue('2026-02-31')).toBe(false)
    expect(getDateInputFormatError('Due date', '2026-02-31')).toBe('Due date must be a valid date.')
  })

  it('normalizes shared board schedule form payloads', () => {
    expect(getBoardScheduleFormPayload({
      name: '  Launch board  ',
      description: '  ',
      startDate: '2026-07-01',
      endDate: '',
    })).toEqual({
      name: 'Launch board',
      description: null,
      startDate: '2026-07-01T00:00:00.000Z',
      endDate: null,
    })
  })

  it('validates reusable board child resource names', () => {
    expect(getBoardResourceNameError({
      maxLength: BOARD_COLUMN_NAME_MAX_LENGTH,
      name: '',
      resourceLabel: 'Column',
    })).toBe('Column name is required.')

    expect(getBoardResourceNameError({
      existingItems: [
        { id: 'status-open', name: 'Open' },
        { id: 'status-done', name: 'Done' },
      ],
      maxLength: BOARD_COLUMN_NAME_MAX_LENGTH,
      name: ' open ',
      resourceLabel: 'Status',
    })).toBe('Status name already exists for this board.')
  })

  it('keeps board management permission rules in one place', () => {
    expect(canManageBoardResources({
      isActive: true,
      isOwner: true,
      isProjectActive: true,
    })).toBe(true)

    expect(canManageBoardResources({
      isActive: true,
      isOwner: false,
      isProjectActive: true,
    })).toBe(false)

    expect(canCreateBoardTasks({
      isActive: true,
      isActiveMember: true,
      isOwner: false,
      isProjectActive: true,
    })).toBe(true)

    expect(canCreateBoardTasks({
      isActive: true,
      isActiveMember: false,
      isOwner: false,
      isProjectActive: true,
    })).toBe(false)
  })

  it('formats shared board resource mutation errors', () => {
    expect(toReadableBoardResourceMutationError(
      new ApiError({
        details: { errors: { name: ['Name is required.'] } },
        message: 'Validation failed.',
        status: 400,
        statusText: 'Bad Request',
      }),
      'status',
      'Unable to save status.',
    )).toBe('Name is required.')

    expect(toReadableBoardResourceMutationError(
      new ApiError({
        message: '',
        status: 403,
        statusText: 'Forbidden',
      }),
      'status',
      'Unable to save status.',
    )).toBe('You do not have permission to manage statuses for this board.')
  })
})
