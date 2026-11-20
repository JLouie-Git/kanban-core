import { lazy, Suspense } from 'react'
import { Navigate, Route, Routes, useLocation } from 'react-router-dom'
import { LoadingState } from '../components/StateComponents'
import { PROJECTS_PATH } from '../projects/projectPaths'
import { ADMIN_DASHBOARD_PATH, USER_DASHBOARD_PATH } from './dashboardPaths'
import { PageLoadBoundary } from './PageLoadBoundary'
import { AdminLayout } from './layouts/AdminLayout'
import { AuthenticatedLayout } from './layouts/AuthenticatedLayout'
import { PublicLayout } from './layouts/PublicLayout'
import { AdminDashboardPage } from './pages/AdminDashboardPage'
import { NotFoundPage } from './pages/NotFoundPage'
import { UserDashboardPage } from './pages/UserDashboardPage'
// Keep token-bearing flows eager so they remove credentials from the URL immediately.
import { PasswordRecoveryPage } from './pages/PasswordRecoveryPage'
import { VerifyEmailPage } from './pages/VerifyEmailPage'

const AdminProjectDetailsPage = lazy(() => import('./pages/AdminPages').then(module => ({ default: module.AdminProjectDetailsPage })))
const AdminProjectsPage = lazy(() => import('./pages/AdminPages').then(module => ({ default: module.AdminProjectsPage })))
const AdminUsersPage = lazy(() => import('./pages/AdminPages').then(module => ({ default: module.AdminUsersPage })))
const BoardPage = lazy(() => import('./pages/BoardPage').then(module => ({ default: module.BoardPage })))
const LoginPage = lazy(() => import('./pages/LoginPage').then(module => ({ default: module.LoginPage })))
const ProjectDetailsPage = lazy(() => import('./pages/ProjectDetailsPage').then(module => ({ default: module.ProjectDetailsPage })))
const ProjectEditPage = lazy(() => import('./pages/ProjectEditPage').then(module => ({ default: module.ProjectEditPage })))
const ProjectMembersPage = lazy(() => import('./pages/ProjectMembersPage').then(module => ({ default: module.ProjectMembersPage })))
const ProjectsPage = lazy(() => import('./pages/ProjectsPage').then(module => ({ default: module.ProjectsPage })))
const ProfilePage = lazy(() => import('./pages/ProfilePage').then(module => ({ default: module.ProfilePage })))
const RegisterPage = lazy(() => import('./pages/RegisterPage').then(module => ({ default: module.RegisterPage })))

export function AppRoutes() {
  const { pathname } = useLocation()

  return (
    <PageLoadBoundary pathname={pathname}>
      <Suspense fallback={<main className="page-panel page-loading-panel"><LoadingState title="Loading page" message="Getting the page ready." /></main>}>
        <Routes>
          <Route element={<PublicLayout />}>
            <Route path="/login" element={<LoginPage />} />
            <Route path="/register" element={<RegisterPage />} />
            <Route path="/forgot-password" element={<PasswordRecoveryPage key="forgot-password" />} />
            <Route path="/reset-password" element={<PasswordRecoveryPage key="reset-password" reset />} />
          </Route>

          <Route element={<AuthenticatedLayout />}>
            <Route index element={<Navigate to={USER_DASHBOARD_PATH} replace />} />
            <Route path={USER_DASHBOARD_PATH} element={<UserDashboardPage />} />
            <Route path="/profile" element={<ProfilePage />} />
            <Route path="/verify-email" element={<VerifyEmailPage />} />
            <Route path={PROJECTS_PATH} element={<ProjectsPage />} />
            <Route path="/projects/:projectId/edit" element={<ProjectEditPage />} />
            <Route path="/projects/:projectId/members" element={<ProjectMembersPage />} />
            <Route path="/projects/:projectId/boards/:boardId" element={<BoardPage />} />
            <Route path="/projects/:projectId" element={<ProjectDetailsPage />} />
            <Route path="/administration" element={<AdminLayout />}>
              <Route index element={<Navigate to="dashboard" replace />} />
              <Route path={ADMIN_DASHBOARD_PATH} element={<AdminDashboardPage />} />
              <Route path="users" element={<AdminUsersPage />} />
              <Route path="projects" element={<AdminProjectsPage />} />
              <Route path="projects/:projectId" element={<AdminProjectDetailsPage />} />
            </Route>
          </Route>

          <Route path="*" element={<NotFoundPage />} />
        </Routes>
      </Suspense>
    </PageLoadBoundary>
  )
}
