import { Navigate, Route, Routes } from 'react-router-dom'
import { AdminLayout } from './layouts/AdminLayout'
import { AuthenticatedLayout } from './layouts/AuthenticatedLayout'
import { PublicLayout } from './layouts/PublicLayout'
import {
  AdminProjectDetailsPage,
  AdminProjectsPage,
  AdminUsersPage,
} from './pages/AdminPages'
import { BoardPage } from './pages/BoardPage'
import { LoginPage } from './pages/LoginPage'
import { NotFoundPage } from './pages/NotFoundPage'
import { ProjectDetailsPage } from './pages/ProjectDetailsPage'
import { ProjectEditPage } from './pages/ProjectEditPage'
import { ProjectMembersPage } from './pages/ProjectMembersPage'
import { ProjectsPage } from './pages/ProjectsPage'
import { ProfilePage } from './pages/ProfilePage'
import { RegisterPage } from './pages/RegisterPage'
import { VerifyEmailPage } from './pages/VerifyEmailPage'
import { PasswordRecoveryPage } from './pages/PasswordRecoveryPage'

export function AppRoutes() {
  return (
    <Routes>
      <Route element={<PublicLayout />}>
        <Route path="/login" element={<LoginPage />} />
        <Route path="/register" element={<RegisterPage />} />
        <Route path="/forgot-password" element={<PasswordRecoveryPage key="forgot-password" />} />
        <Route path="/reset-password" element={<PasswordRecoveryPage key="reset-password" reset />} />
      </Route>

      <Route element={<AuthenticatedLayout />}>
        <Route index element={<Navigate to="/profile" replace />} />
        <Route path="/profile" element={<ProfilePage />} />
        <Route path="/verify-email" element={<VerifyEmailPage />} />
        <Route path="/projects" element={<ProjectsPage />} />
        <Route path="/projects/:projectId/edit" element={<ProjectEditPage />} />
        <Route path="/projects/:projectId/members" element={<ProjectMembersPage />} />
        <Route path="/projects/:projectId/boards/:boardId" element={<BoardPage />} />
        <Route path="/projects/:projectId" element={<ProjectDetailsPage />} />
        <Route path="/administration" element={<AdminLayout />}>
          <Route index element={<Navigate to="users" replace />} />
          <Route path="users" element={<AdminUsersPage />} />
          <Route path="projects" element={<AdminProjectsPage />} />
          <Route path="projects/:projectId" element={<AdminProjectDetailsPage />} />
        </Route>
      </Route>

      <Route path="*" element={<NotFoundPage />} />
    </Routes>
  )
}
