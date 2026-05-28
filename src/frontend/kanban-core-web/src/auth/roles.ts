import type { AuthSession } from './authStorage'

const ROLE_CLAIM_KEYS = [
  'role',
  'roles',
  'http://schemas.microsoft.com/ws/2008/06/identity/claims/role',
]

type JwtClaims = Record<string, unknown>

function decodeBase64Url(value: string) {
  const normalized = value.replace(/-/g, '+').replace(/_/g, '/')
  const padded = normalized.padEnd(Math.ceil(normalized.length / 4) * 4, '=')

  return atob(padded)
}

function readJwtClaims(token: string): JwtClaims | null {
  const [, payload] = token.split('.')

  if (!payload) {
    return null
  }

  try {
    const parsed = JSON.parse(decodeBase64Url(payload))

    return parsed && typeof parsed === 'object'
      ? parsed as JwtClaims
      : null
  } catch {
    return null
  }
}

function toRoleList(value: unknown): string[] {
  if (Array.isArray(value)) {
    return value.filter((role): role is string => typeof role === 'string')
  }

  return typeof value === 'string' ? [value] : []
}

export function getSessionRoles(session: AuthSession | null) {
  if (!session) {
    return []
  }

  const claims = readJwtClaims(session.token)

  if (!claims) {
    return []
  }

  return ROLE_CLAIM_KEYS.flatMap((key) => toRoleList(claims[key]))
}

export function sessionHasRole(session: AuthSession | null, roleName: string) {
  return getSessionRoles(session).some(
    (role) => role.toLocaleLowerCase() === roleName.toLocaleLowerCase(),
  )
}
